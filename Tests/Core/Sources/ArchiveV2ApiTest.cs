/* ------------------------------------------------------------------------- */
//
// Copyright (c) 2010 CubeSoft, Inc.
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//  http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
//
/* ------------------------------------------------------------------------- */
using Cube.Tests.Fixtures;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
namespace Cube.FileSystem.SevenZip.Tests;

/* ------------------------------------------------------------------------- */
///
/// ArchiveV2ApiTest
///
/// <summary>
/// v2 追加機能の回帰テスト:
/// - 要望 1: Update(Stream, Stream, renameMap, ...)
/// - 要望 2: VolumeSize によるボリューム分割
/// - 要望 3: AsyncPasswordQuery
/// - 要望 4: ArchiveEntity.IsUnicodeText / RawName
/// - 要望 5: ZipArchiveEntity
/// </summary>
///
/// <remarks>
/// CompressionOption.Validate の判断そのものは CompressionOptionTest が、Stream 版の入口の
/// 配線は WriterRegressionTest が検証する。ここでは、パス版の Save / Update が Validate を
/// 通ること (入口ごとに 1 つ) だけを確かめる。
/// </remarks>
///
/* ------------------------------------------------------------------------- */
[TestFixture]
internal class ArchiveV2ApiTest : FileFixture
{
    /// <summary>基底型そのものではない（ブロックが危険な）同期コンテキストを模す。</summary>
    private sealed class CapturedContext : SynchronizationContext { }

    #region Unsupported options

    /// <summary>Tar 形式の Save に VolumeSize を指定すると、NotSupportedException で拒否される。</summary>
    [Test]
    public void Save_ATarWithAVolumeSize_IsNotSupported()
    {
        var dest = Get(nameof(Save_ATarWithAVolumeSize_IsNotSupported), "out.tar");
        using var writer = new ArchiveWriter(Format.Tar, new CompressionOption { VolumeSize = 1024 });

        Assert.That(() => writer.Save(dest), Throws.TypeOf<NotSupportedException>()
            .With.Message.EqualTo("VolumeSize is not supported when saving Format.Tar archives."));
    }

    /// <summary>パスの Update に VolumeSize を指定すると、NotSupportedException で拒否される。</summary>
    [Test]
    public void Update_ByPathWithAVolumeSize_IsNotSupported()
    {
        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { VolumeSize = 1024 });

        Assert.That(() => writer.Update("source.zip", "destination.zip"),
            Throws.TypeOf<NotSupportedException>()
                .With.Message.EqualTo("VolumeSize is not supported by Update."));
    }

    /// <summary>Tar 形式のパスの Update は、NotSupportedException で拒否される。</summary>
    [Test]
    public void Update_ByPathOfATar_IsNotSupported()
    {
        using var writer = new ArchiveWriter(Format.Tar);

        Assert.That(() => writer.Update("source.tar", "destination.tar"),
            Throws.TypeOf<NotSupportedException>()
                .With.Message.EqualTo("Update is not supported for TAR format."));
    }

    /// <summary>パスの Save は、Validate で不正なオプションを拒否する。</summary>
    [Test]
    public void Save_ByPathWithInvalidOptions_IsRejected()
    {
        var dest = Get(nameof(Save_ByPathWithInvalidOptions_IsRejected), "out.7z");
        using var writer = new ArchiveWriter(Format.SevenZip, new CompressionOption { ThreadCount = -1 });

        Assert.That(() => writer.Save(dest), Throws.TypeOf<ArgumentOutOfRangeException>()
            .With.Message.EqualTo(NegativeThreadCountMessage));
    }

    /// <summary>パスの Update は、Validate で不正なオプションを拒否する。</summary>
    [Test]
    public void Update_ByPathWithInvalidOptions_IsRejected()
    {
        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { ThreadCount = -1 });

        Assert.That(() => writer.Update("source.zip", "destination.zip"),
            Throws.TypeOf<ArgumentOutOfRangeException>().With.Message.EqualTo(NegativeThreadCountMessage));
    }

    /// <summary>同じストリームを source と dest に渡す Update は、dest がシークできないと拒否される。</summary>
    [Test]
    public void Update_OfTheSameNonSeekableStream_IsRejected()
    {
        using var stream = new NonSeekableStream();
        using var writer = new ArchiveWriter(Format.Zip);

        Assert.That(() => writer.Update(stream, stream), Throws.TypeOf<InvalidOperationException>()
            .With.Message.EqualTo("The destination stream must be seekable for in-place update " +
                "(source and dest reference the same stream)."));
    }

    #endregion

    #region Reader

    /// <summary>Zip 以外で CodePage を指定すると、ArgumentException で拒否される。</summary>
    [Test]
    public void Reader_NonZipCodePage_IsRejected()
    {
        var src = GetSource("SampleEmpty.7z");

        Assert.That(() => new ArchiveReader(src, new ArchiveOption { CodePage = CodePage.Japanese }),
            Throws.TypeOf<ArgumentException>().With.Message.EqualTo(new ArgumentException(
                "ArchiveOption.Encoding/CodePage is only supported for Format.Zip, not SevenZip.",
                "options").Message));
    }

    #endregion

    #region RenameMap

    /// <summary>renameMap で指定したエントリのパスだけが差し替わる。</summary>
    [Test]
    public void RenameMap_BasicRename()
    {
        var original = ZipOf("a.txt");
        var index = IndexOf(original, "a.txt");
        using var updated = new MemoryStream();

        using (var writer = new ArchiveWriter(Format.Zip))
        {
            writer.Update(new MemoryStream(original), updated,
                renameMap: new Dictionary<int, string> { { index, "renamed/new.txt" } });
        }

        Assert.That(NamesOf(updated), Is.EqualTo(new[] { "renamed\\new.txt" }));
    }

    /// <summary>renameMap で値を null にしたエントリは、削除される。</summary>
    [Test]
    public void RenameMap_NullValueDeletes()
    {
        var original = ZipOf("keep.txt", "delete.txt");
        var index = IndexOf(original, "delete.txt");
        using var updated = new MemoryStream();

        using (var writer = new ArchiveWriter(Format.Zip))
        {
            writer.Update(new MemoryStream(original), updated,
                renameMap: new Dictionary<int, string> { { index, null } });
        }

        Assert.That(NamesOf(updated), Is.EqualTo(new[] { "keep.txt" }));
    }

    /// <summary>renameMap の値が安全なパス要素を持たないと、ArgumentException で拒否される。</summary>
    [Test]
    public void RenameMap_ParentOnlyValue_IsRejected()
    {
        var original = ZipOf("keep.txt");
        using var updated = new MemoryStream();
        using var writer = new ArchiveWriter(Format.Zip);

        Assert.That(() => writer.Update(new MemoryStream(original), updated,
            renameMap: new Dictionary<int, string> { { 0, "../.." } }),
            Throws.TypeOf<ArgumentException>().With.Message.EqualTo(new ArgumentException(
                "The renamed archive path must contain at least one safe path segment.",
                "renameMap").Message));
    }

    /// <summary>安全でない rename 値で拒否されたとき、出力には何も書かれない。</summary>
    [Test]
    public void RenameMap_ParentOnlyValue_WritesNothing()
    {
        var original = ZipOf("keep.txt");
        using var updated = new MemoryStream();
        using var writer = new ArchiveWriter(Format.Zip);

        Assert.Catch<ArgumentException>(() => writer.Update(new MemoryStream(original), updated,
            renameMap: new Dictionary<int, string> { { 0, "../.." } }));

        Assert.That(updated.Length, Is.EqualTo(0));
    }

    /// <summary>ヘッダー暗号化の書庫を誤ったパスワードで更新すると、Reader と同じ SevenZipException になる。</summary>
    [Test]
    public void Update_HeaderEncryptedWithAWrongPassword_ThrowsSevenZipException()
    {
        using var source = File.OpenRead(GetSource("PasswordHeader.7z"));
        using var destination = new MemoryStream();
        using var writer = new ArchiveWriter(Format.SevenZip);

        Assert.That(() => writer.Update(source, destination, sourcePassword: "wrong"),
            Throws.TypeOf<SevenZipException>());
    }

    /// <summary>パスの Update は、sourcePassword でヘッダー暗号化の書庫を開く。</summary>
    [Test]
    public void Update_ByPathWithTheSourcePassword_OpensTheHeaderEncryptedSource()
    {
        var dest = Get(nameof(Update_ByPathWithTheSourcePassword_OpensTheHeaderEncryptedSource), "out.7z");
        using (var writer = new ArchiveWriter(Format.SevenZip))
        {
            writer.Update(GetSource("PasswordHeader.7z"), dest, "password", null);
        }

        using var reader = new ArchiveReader(dest, "password");
        Assert.That(reader.Items.Select(e => e.FullName),
            Is.EqualTo(new[] { "Password", @"Password\Second.txt", @"Password\First.txt" }));
    }

    #endregion

    #region AsyncPasswordQuery

    /// <summary>
    /// ハンドラが返した文字列が Value になり、Cancel は false のままである。
    /// </summary>
    /// <remarks>
    /// NUnit はテスト実行スレッドに SafeSynchronizationContext を設定する。これはスレッドプールへ
    /// 委譲する実装でブロックしても継続が進むため、AsyncPasswordQuery のデッドロックガードに対して
    /// AllowBlockingOnCapturedContext=true で明示的にオプトアウトする（ガード自体の検証は
    /// AsyncPasswordQuery_ThrowsOnCapturedContext で行う）。
    /// </remarks>
    [Test]
    public void AsyncPasswordQuery_ReturnsPassword()
    {
        var query = new AsyncPasswordQuery(async _ => { await Task.Yield(); return "secret"; })
        {
            AllowBlockingOnCapturedContext = true,
        };
        var message = new QueryMessage<string, string>("test");

        query.Request(message);

        Assert.That((message.Value, message.Cancel), Is.EqualTo(("secret", false)));
    }

    /// <summary>ハンドラが空文字を返すと、Cancel が true になり Value は null になる。</summary>
    [Test]
    public void AsyncPasswordQuery_EmptyStringCancels()
    {
        var query = new AsyncPasswordQuery(async _ => { await Task.Yield(); return string.Empty; })
        {
            AllowBlockingOnCapturedContext = true,
        };
        var message = new QueryMessage<string, string>("test");

        query.Request(message);

        Assert.That((message.Value, message.Cancel), Is.EqualTo(((string)null, true)));
    }

    /// <summary>取り消し済みのトークンを渡すと、ハンドラを待たずに Cancel が true になる。</summary>
    [Test]
    public void AsyncPasswordQuery_CancellationTokenCancels()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var query = new AsyncPasswordQuery(
            async ct => { await Task.Delay(5000, ct); return "unreached"; },
            cts.Token)
        {
            AllowBlockingOnCapturedContext = true,
        };
        var message = new QueryMessage<string, string>("test");

        query.Request(message);

        Assert.That((message.Value, message.Cancel), Is.EqualTo(((string)null, true)));
    }

    /// <summary>ハンドラの例外は、そのまま呼び出し元へ伝わる。</summary>
    [Test]
    public void AsyncPasswordQuery_HandlerExceptionPropagates()
    {
        var query = new AsyncPasswordQuery(_ =>
            Task.FromException<string>(new InvalidOperationException("handler failed")))
        {
            AllowBlockingOnCapturedContext = true,
        };
        var message = new QueryMessage<string, string>("test");

        Assert.That(() => query.Request(message),
            Throws.TypeOf<InvalidOperationException>().With.Message.EqualTo("handler failed"));
    }

    /// <summary>ハンドラが制御文字を含む文字列を返すと、ArgumentException で拒否される。</summary>
    [Test]
    public void AsyncPasswordQuery_ControlCharacterThrows()
    {
        var query = new AsyncPasswordQuery(_ => Task.FromResult("secret\nvalue"))
        {
            AllowBlockingOnCapturedContext = true,
        };
        var message = new QueryMessage<string, string>("test");

        Assert.That(() => query.Request(message), Throws.TypeOf<ArgumentException>()
            .With.Message.EqualTo(new ArgumentException(
                "The password handler returned a value containing control characters.",
                "message").Message));
    }

    /// <summary>
    /// 同期コンテキストが捕捉されている状態では、既定でデッドロックガードが働いて
    /// InvalidOperationException を投げる（型名の denylist ではなく、捕捉の有無で判定する）。
    /// </summary>
    [Test]
    public void AsyncPasswordQuery_ThrowsOnCapturedContext()
    {
        // 旧実装は型名に Dispatcher / WindowsForms / AspNet を含むかで判定していたため、
        // Avalonia / Blazor / Unity / 独自実装のような名前のコンテキストをすり抜けていた。
        var query = new AsyncPasswordQuery(_ => Task.FromResult("secret"));
        var message = new QueryMessage<string, string>("test");

        // 実行環境の既定コンテキストに頼らず、捕捉された状態をこのテストで明示的に作る
        // （NUnit の実行方式によっては Current が null になり、検証が成立しなくなるため）。
        var previous = SynchronizationContext.Current;
        var context  = new CapturedContext();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            Assert.That(() => query.Request(message), Throws.TypeOf<InvalidOperationException>()
                .With.Message.StartsWith("AsyncPasswordQuery.Request must not be called while a " +
                    "synchronization context is captured (detected: " +
                    context.GetType().FullName + ")."));
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    #endregion

    #region ArchiveEntity / ZipArchiveEntity

    /// <summary>ASCII のエントリ名だけを持つ ZIP は、すべてのエントリが IsUnicodeText になる。</summary>
    [Test]
    public void ArchiveEntity_IsUnicodeText_SimpleAscii()
    {
        using var reader = new ArchiveReader(GetSource("Sample.zip"));

        Assert.That(reader.Items.Select(e => e.IsUnicodeText), Is.All.True);
    }

    /// <summary>ASCII のエントリ名を持つ ZIP の RawName は、パス区切りを含めて名前そのものになる。</summary>
    [Test]
    public void ArchiveEntity_RawName_SimpleAscii()
    {
        using var reader = new ArchiveReader(GetSource("Sample.zip"));

        Assert.That(reader.Items.Select(e => e.RawName),
            Is.EqualTo(new[] { "Sample", @"Sample\Bar.txt", @"Sample\Bas.txt", @"Sample\Foo.txt" }));
    }

    /// <summary>Format.Zip で開いた ArchiveReader の Items は、ZipArchiveEntity である。</summary>
    [Test]
    public void ZipArchiveEntity_ItemsAreZipEntities()
    {
        using var reader = new ArchiveReader(GetSource("Sample.zip"));

        Assert.That(reader.Items.Select(e => e.GetType()),
            Is.All.EqualTo(typeof(ZipArchiveEntity)));
    }

    /// <summary>ZipArchiveEntity.Method は、圧縮方式の名前になる。</summary>
    [Test]
    public void ZipArchiveEntity_Method()
    {
        var entity = FirstZipFile();

        Assert.That(entity.Method, Is.EqualTo("Deflate"));
    }

    /// <summary>ZipArchiveEntity.PackedSize は、Sample.zip の最初のファイル (Bar.txt, 7816 bytes) の圧縮後のサイズになる。</summary>
    [Test]
    public void ZipArchiveEntity_PackedSize()
    {
        var entity = FirstZipFile();

        Assert.That(entity.PackedSize, Is.EqualTo(2589L));
    }

    /// <summary>7z.dll が対応しない Obsolete のフィールドは、すべて null になる。</summary>
    [Test]
    public void ZipArchiveEntity_UnsupportedFieldsAreNull()
    {
        var entity = FirstZipFile();

#pragma warning disable CS0618
        Assert.That(new object[]
        {
            entity.GeneralPurposeBitFlag, entity.ExtraField, entity.MadeByVersion, entity.VersionNeeded,
        }, Is.All.Null);
#pragma warning restore CS0618
    }

    /// <summary>7z 書庫の Items は、基底の ArchiveEntity だけである。</summary>
    [Test]
    public void ZipArchiveEntity_NotCreatedForNonZip()
    {
        var dest = Get(nameof(ZipArchiveEntity_NotCreatedForNonZip), "out.7z");
        using (var writer = new ArchiveWriter(Format.SevenZip))
        {
            writer.Add(GetSource("Sample.txt"));
            writer.Save(dest);
        }

        using var reader = new ArchiveReader(dest);
        Assert.That(reader.Items.Select(e => e.GetType()), Is.EqualTo(new[] { typeof(ArchiveEntity) }));
    }

    #endregion

    #region VolumeSize

    /// <summary>VolumeSize ごとに、dest.001 から連番の 4 つのボリュームへ分割される。</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void VolumeSize_SevenZip_SplitsIntoNumberedParts(bool flushToDisk)
    {
        var dest = SaveInVolumes(nameof(VolumeSize_SevenZip_SplitsIntoNumberedParts), flushToDisk, ChunkSize);

        Assert.That(VolumesOf(dest), Is.EqualTo(
            new[] { $"{dest}.001", $"{dest}.002", $"{dest}.003", $"{dest}.004" }));
    }

    /// <summary>最後を除くすべてのボリュームは、ちょうど VolumeSize のサイズになる。</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void VolumeSize_SevenZip_FillsEveryPartButTheLast(bool flushToDisk)
    {
        var dest = SaveInVolumes(nameof(VolumeSize_SevenZip_FillsEveryPartButTheLast), flushToDisk, ChunkSize);

        Assert.That(VolumesOf(dest).SkipLast(1).Select(e => new FileInfo(e).Length),
            Is.EqualTo(new long[] { ChunkSize, ChunkSize, ChunkSize }));
    }

    /// <summary>全ボリュームを結合して展開すると、元のファイルと同じ内容に復元される。</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void VolumeSize_SevenZip_JoinedPartsRestoreTheOriginals(bool flushToDisk)
    {
        var name = $"{nameof(VolumeSize_SevenZip_JoinedPartsRestoreTheOriginals)}_{flushToDisk}";
        var dest = SaveInVolumes(name, flushToDisk, ChunkSize);
        var joined = Get(name, "joined.7z");
        using (var output = File.Create(joined))
        {
            foreach (var part in VolumesOf(dest))
            {
                using var input = File.OpenRead(part);
                input.CopyTo(output);
            }
        }

        var extracted = Get(name, "extracted");
        using (var reader = new ArchiveReader(joined)) reader.Save(extracted);

        Assert.That(HashesOf(Io.Combine(extracted, "src")), Is.EqualTo(HashesOf(Get(name, "src"))));
    }

    /// <summary>
    /// 分割の保存後、新しい分割数を超える正規名の旧ボリュームだけが削除され、
    /// 類似名のファイルとディレクトリは残る。
    /// </summary>
    [Test]
    public void VolumeSize_SevenZip_DeletesOnlyTheStaleVolumes()
    {
        var name = nameof(VolumeSize_SevenZip_DeletesOnlyTheStaleVolumes);
        var dest = Get(name, "dest", "out.7z");
        Io.CreateDirectory(Io.GetDirectoryName(dest));
        File.WriteAllText($"{dest}.005", "stale");
        File.WriteAllText($"{dest}.0005", "similar");
        File.WriteAllText($"{dest}.005x", "similar");
        Directory.CreateDirectory($"{dest}.006");

        SaveInVolumes(name, false, ChunkSize * 2);

        Assert.That(Directory.GetFileSystemEntries(Io.GetDirectoryName(dest))
                .Select(Path.GetFileName).OrderBy(e => e, StringComparer.Ordinal),
            Is.EqualTo(new[] { "out.7z.0005", "out.7z.001", "out.7z.002", "out.7z.005x", "out.7z.006" }));
    }

    /// <summary>VolumeSize が 0 (既定) なら、分割されず dest だけが生成される。</summary>
    [Test]
    public void VolumeSize_Zero_NoSplit()
    {
        var dest = Get(nameof(VolumeSize_Zero_NoSplit), "out.7z");

        using (var writer = new ArchiveWriter(Format.SevenZip))
        {
            writer.Add(GetSource("Sample.txt"));
            writer.Save(dest);
        }

        Assert.That(FilesOf(Io.GetDirectoryName(dest)), Is.EqualTo(new[] { dest }));
    }

    #endregion

    #region FlushToDisk / AtomicSave

    /// <summary>FlushToDisk を指定したパスの Save は、読み取れるアーカイブを作る。</summary>
    [Test]
    public void FlushToDisk_PathBasedSave_Completes()
    {
        var dest = Get(nameof(FlushToDisk_PathBasedSave_Completes), "out.zip");

        using (var writer = new ArchiveWriter(Format.Zip, new CompressionOption { FlushToDisk = true }))
        {
            writer.Add(GetSource("Sample.txt"));
            writer.Save(dest);
        }

        Assert.That(NamesOf(dest), Is.EqualTo(new[] { "Sample.txt" }));
    }

    /// <summary>AtomicSave で新規ファイルを保存すると、dest のほかに tmp・bak が残らない。</summary>
    [Test]
    public void AtomicSave_NewFile_LeavesOnlyTheDestination()
    {
        var (dir, dest) = SaveAtomicallyAsNew(nameof(AtomicSave_NewFile_LeavesOnlyTheDestination));

        Assert.That(FilesOf(dir), Is.EqualTo(new[] { dest }));
    }

    /// <summary>AtomicSave で新規ファイルを保存すると、dest が有効なアーカイブになる。</summary>
    [Test]
    public void AtomicSave_NewFile_StoresTheEntry()
    {
        var (_, dest) = SaveAtomicallyAsNew(nameof(AtomicSave_NewFile_StoresTheEntry));

        Assert.That(NamesOf(dest), Is.EqualTo(new[] { "Sample.txt" }));
    }

    /// <summary>AtomicSave + KeepBackupOnUpdate の上書きで、LastBackupPath は dest と同じフォルダーの GUID.bak になる。</summary>
    [Test]
    public void AtomicSave_OverwriteKeepingBackup_BackupPathHasTheGeneratedShape()
    {
        var result = OverwriteAtomically(nameof(AtomicSave_OverwriteKeepingBackup_BackupPathHasTheGeneratedShape),
            KeepBackupOption());

        Assert.That(result.Backup, Does.Match(BackupPattern(result.Dir)));
    }

    /// <summary>退避された .bak は、上書き前の dest とバイト列が一致する。</summary>
    [Test]
    public void AtomicSave_OverwriteKeepingBackup_BackupHoldsTheOriginalBytes()
    {
        var result = OverwriteAtomically(nameof(AtomicSave_OverwriteKeepingBackup_BackupHoldsTheOriginalBytes),
            KeepBackupOption());

        Assert.That(File.ReadAllBytes(result.Backup), Is.EqualTo(result.Original));
    }

    /// <summary>上書き後の dest は、新しい内容になる。</summary>
    [Test]
    public void AtomicSave_OverwriteKeepingBackup_DestinationHoldsTheNewEntry()
    {
        var result = OverwriteAtomically(nameof(AtomicSave_OverwriteKeepingBackup_DestinationHoldsTheNewEntry),
            KeepBackupOption());

        Assert.That(NamesOf(result.Dest), Is.EqualTo(new[] { "Sample.tar" }));
    }

    /// <summary>上書き後のフォルダーには、dest と .bak のほかに tmp が残らない。</summary>
    [Test]
    public void AtomicSave_OverwriteKeepingBackup_LeavesOnlyTheDestinationAndTheBackup()
    {
        var result = OverwriteAtomically(
            nameof(AtomicSave_OverwriteKeepingBackup_LeavesOnlyTheDestinationAndTheBackup), KeepBackupOption());

        Assert.That(FilesOf(result.Dir), Is.EqualTo(Sorted(result.Dest, result.Backup)));
    }

    /// <summary>KeepBackupOnUpdate が false (既定) なら、LastBackupPath は null のままになる。</summary>
    [Test]
    public void AtomicSave_OverwriteByDefault_HasNoBackupPath()
    {
        var result = OverwriteAtomically(nameof(AtomicSave_OverwriteByDefault_HasNoBackupPath),
            new CompressionOption { AtomicSave = true });

        Assert.That(result.Backup, Is.Null);
    }

    /// <summary>KeepBackupOnUpdate が false (既定) なら、.bak は削除され dest だけが残る。</summary>
    [Test]
    public void AtomicSave_OverwriteByDefault_LeavesOnlyTheDestination()
    {
        var result = OverwriteAtomically(nameof(AtomicSave_OverwriteByDefault_LeavesOnlyTheDestination),
            new CompressionOption { AtomicSave = true });

        Assert.That(FilesOf(result.Dir), Is.EqualTo(new[] { result.Dest }));
    }

    #endregion

    #region Self update

    /// <summary>自己更新 (src == dest) で KeepBackupOnUpdate を指定すると、LastBackupPath は GUID.bak になる。</summary>
    [Test]
    public void Update_SelfUpdateKeepingBackup_BackupPathHasTheGeneratedShape()
    {
        var result = UpdateItself(nameof(Update_SelfUpdateKeepingBackup_BackupPathHasTheGeneratedShape),
            new CompressionOption { KeepBackupOnUpdate = true });

        Assert.That(result.Backup, Does.Match(BackupPattern(result.Dir)));
    }

    /// <summary>自己更新で保持された .bak は、初回保存時の ZIP とバイト列が一致する (rename の向きの保証)。</summary>
    [Test]
    public void Update_SelfUpdateKeepingBackup_BackupHoldsTheOriginalBytes()
    {
        var result = UpdateItself(nameof(Update_SelfUpdateKeepingBackup_BackupHoldsTheOriginalBytes),
            new CompressionOption { KeepBackupOnUpdate = true });

        Assert.That(File.ReadAllBytes(result.Backup), Is.EqualTo(result.Original));
    }

    /// <summary>自己更新後の dest は、更新後の内容になる。</summary>
    [Test]
    public void Update_SelfUpdateKeepingBackup_ArchiveHoldsTheUpdatedEntry()
    {
        var result = UpdateItself(nameof(Update_SelfUpdateKeepingBackup_ArchiveHoldsTheUpdatedEntry),
            new CompressionOption { KeepBackupOnUpdate = true });

        Assert.That(NamesOf(result.Archive), Is.EqualTo(new[] { "Sample.tar" }));
    }

    /// <summary>自己更新後のフォルダーには、dest と .bak のほかに tmp が残らない。</summary>
    [Test]
    public void Update_SelfUpdateKeepingBackup_LeavesOnlyTheArchiveAndTheBackup()
    {
        var result = UpdateItself(nameof(Update_SelfUpdateKeepingBackup_LeavesOnlyTheArchiveAndTheBackup),
            new CompressionOption { KeepBackupOnUpdate = true });

        Assert.That(FilesOf(result.Dir), Is.EqualTo(Sorted(result.Archive, result.Backup)));
    }

    /// <summary>KeepBackupOnUpdate が false (既定) の自己更新では、LastBackupPath は null になる。</summary>
    [Test]
    public void Update_SelfUpdateByDefault_HasNoBackupPath()
    {
        var result = UpdateItself(nameof(Update_SelfUpdateByDefault_HasNoBackupPath), new CompressionOption());

        Assert.That(result.Backup, Is.Null);
    }

    /// <summary>KeepBackupOnUpdate が false (既定) の自己更新では、.bak は削除され dest だけが残る。</summary>
    [Test]
    public void Update_SelfUpdateByDefault_LeavesOnlyTheArchive()
    {
        var result = UpdateItself(nameof(Update_SelfUpdateByDefault_LeavesOnlyTheArchive), new CompressionOption());

        Assert.That(FilesOf(result.Dir), Is.EqualTo(new[] { result.Archive }));
    }

    /// <summary>大文字小文字だけが違う dest は同じファイルとみなされ、自己更新として .bak を退避する。</summary>
    [Test]
    public void Update_ADestinationDifferingOnlyInCase_IsASelfUpdate()
    {
        var dir = NewDirectory(nameof(Update_ADestinationDifferingOnlyInCase_IsASelfUpdate));
        var archive = Path.Combine(dir, "test.zip");
        using (var first = new ArchiveWriter(Format.Zip))
        {
            first.Add(GetSource("Sample.txt"));
            first.Save(archive);
        }

        string backup;
        using (var writer = new ArchiveWriter(Format.Zip, new CompressionOption { KeepBackupOnUpdate = true }))
        {
            writer.Remove("Sample.txt");
            writer.Add(GetSource("Sample.tar"));
            writer.Update(archive, Path.Combine(dir, "TEST.ZIP"));
            backup = writer.LastBackupPath;
        }

        Assert.That(backup, Does.Match(BackupPattern(dir)));
    }

    #endregion

    #region ArchiveUpdateException / BackupPaths

    /// <summary>ArchiveUpdateException は、手動復旧に必要な OriginalPath / BackupPath と内側の例外を保持する。</summary>
    [Test]
    public void ArchiveUpdateException_ExposesRecoveryPaths()
    {
        var inner = new IOException("move failed");

        var error = new ArchiveUpdateException("failed", @"C:\dir\a.zip", @"C:\dir\a.bak", inner);

        Assert.That((error.OriginalPath, error.BackupPath, error.InnerException, error.Message),
            Is.EqualTo((@"C:\dir\a.zip", @"C:\dir\a.bak", (Exception)inner, "failed")));
    }

    /// <summary>2 回目の Save では、前回の .bak が自動削除され、最新の .bak だけがフォルダーに残る。</summary>
    [Test]
    public void BackupPaths_MultipleCalls_LeavesOnlyTheLatestBackup()
    {
        var result = SaveTwiceKeepingBackup(nameof(BackupPaths_MultipleCalls_LeavesOnlyTheLatestBackup));

        Assert.That(FilesOf(result.Dir), Is.EqualTo(Sorted(result.Dest, result.Second)));
    }

    /// <summary>BackupPaths には、最新の .bak だけが残る。</summary>
    [Test]
    public void BackupPaths_MultipleCalls_HoldsOnlyTheLatestBackup()
    {
        var result = SaveTwiceKeepingBackup(nameof(BackupPaths_MultipleCalls_HoldsOnlyTheLatestBackup));

        Assert.That(result.Paths, Is.EqualTo(new[] { result.Second }));
    }

    /// <summary>Save のたびに、別の GUID.bak のパスが生成される。</summary>
    [Test]
    public void BackupPaths_MultipleCalls_GeneratesANewBackupPathEachTime()
    {
        var result = SaveTwiceKeepingBackup(nameof(BackupPaths_MultipleCalls_GeneratesANewBackupPathEachTime));

        Assert.That(result.Second, Is.Not.EqualTo(result.First));
    }

    /// <summary>Save のたびに生成される .bak は、どちらも dest と同じフォルダーの GUID.bak になる。</summary>
    [Test]
    public void BackupPaths_MultipleCalls_BackupPathsHaveTheGeneratedShape()
    {
        var result = SaveTwiceKeepingBackup(nameof(BackupPaths_MultipleCalls_BackupPathsHaveTheGeneratedShape));

        Assert.That(new[] { result.First, result.Second }, Is.All.Matches(BackupPattern(result.Dir)));
    }

    #endregion

    #region Implementations

    private const int ChunkSize = 8 * 1024;

    private static readonly string NegativeThreadCountMessage = new ArgumentOutOfRangeException(
        "ThreadCount", -1, "ThreadCount must be zero (auto) or positive.").Message;

    /// <summary>dest と同じフォルダーに作られる GUID.bak のパスを照合する正規表現を返す。</summary>
    private static string BackupPattern(string dir) =>
        "^" + Regex.Escape(dir + Path.DirectorySeparatorChar) + "[0-9a-f]{32}\\.bak$";

    private static CompressionOption KeepBackupOption() => new()
    {
        AtomicSave         = true,
        KeepBackupOnUpdate = true,
        FlushToDisk        = true,
    };

    private string NewDirectory(string name)
    {
        var dir = Get(name);
        Io.CreateDirectory(dir);
        return dir;
    }

    /// <summary>フォルダー直下のファイルを、序数順の絶対パスで返す。</summary>
    private static string[] FilesOf(string dir) => Sorted(Directory.GetFiles(dir));

    private static string[] Sorted(params string[] paths) =>
        [.. paths.OrderBy(e => e, StringComparer.Ordinal)];

    private static List<string> NamesOf(string archive)
    {
        using var reader = new ArchiveReader(archive);
        return [.. reader.Items.Select(e => e.FullName)];
    }

    private static List<string> NamesOf(Stream archive)
    {
        archive.Position = 0;
        using var reader = new ArchiveReader(archive);
        return [.. reader.Items.Select(e => e.FullName)];
    }

    private static int IndexOf(byte[] archive, string name)
    {
        using var reader = new ArchiveReader(new MemoryStream(archive));
        return reader.Items.Single(e => e.FullName == name).Index;
    }

    /// <summary>指定した名前のエントリだけを持つ ZIP を作る (内容は名前の文字列)。</summary>
    private static byte[] ZipOf(params string[] names)
    {
        var sources = names.Select(e => new MemoryStream(Encoding.UTF8.GetBytes(e))).ToList();
        try
        {
            using var output = new MemoryStream();
            using (var writer = new ArchiveWriter(Format.Zip))
            {
                for (var i = 0; i < names.Length; i++) writer.Add(sources[i], names[i]);
                writer.Save(output);
            }
            return output.ToArray();
        }
        finally { foreach (var e in sources) e.Dispose(); }
    }

    private ZipArchiveEntity FirstZipFile()
    {
        using var reader = new ArchiveReader(GetSource("Sample.zip"));
        return (ZipArchiveEntity)reader.Items.First(e => !e.IsDirectory);
    }

    private (string Dir, string Dest) SaveAtomicallyAsNew(string name)
    {
        var dir = NewDirectory(name);
        var dest = Path.Combine(dir, "out.zip");

        using var writer = new ArchiveWriter(Format.Zip,
            new CompressionOption { AtomicSave = true, FlushToDisk = true });
        writer.Add(GetSource("Sample.txt"));
        writer.Save(dest);
        return (dir, dest);
    }

    /// <summary>Sample.txt の ZIP を、Sample.tar だけの ZIP で AtomicSave 上書きする。</summary>
    private (string Dir, string Dest, byte[] Original, string Backup) OverwriteAtomically(
        string name, CompressionOption option)
    {
        var dir = NewDirectory(name);
        var dest = Path.Combine(dir, "out.zip");
        using (var first = new ArchiveWriter(Format.Zip))
        {
            first.Add(GetSource("Sample.txt"));
            first.Save(dest);
        }
        var original = File.ReadAllBytes(dest);

        using var second = new ArchiveWriter(Format.Zip, option);
        second.Add(GetSource("Sample.tar"));
        second.Save(dest);
        return (dir, dest, original, second.LastBackupPath);
    }

    /// <summary>Sample.txt の ZIP を、Sample.tar だけの ZIP へ自己更新 (src == dest) する。</summary>
    private (string Dir, string Archive, byte[] Original, string Backup) UpdateItself(
        string name, CompressionOption option)
    {
        var dir = NewDirectory(name);
        var archive = Path.Combine(dir, "test.zip");
        using (var first = new ArchiveWriter(Format.Zip))
        {
            first.Add(GetSource("Sample.txt"));
            first.Save(archive);
        }
        var original = File.ReadAllBytes(archive);

        using var writer = new ArchiveWriter(Format.Zip, option);
        writer.Remove("Sample.txt");
        writer.Add(GetSource("Sample.tar"));
        writer.Update(archive, archive);
        return (dir, archive, original, writer.LastBackupPath);
    }

    private (string Dir, string Dest, string First, string Second, string[] Paths) SaveTwiceKeepingBackup(
        string name)
    {
        var dir = NewDirectory(name);
        var dest = Path.Combine(dir, "out.zip");
        using (var initial = new ArchiveWriter(Format.Zip))
        {
            initial.Add(GetSource("Sample.txt"));
            initial.Save(dest);
        }

        using var writer = new ArchiveWriter(Format.Zip,
            new CompressionOption { AtomicSave = true, KeepBackupOnUpdate = true });
        writer.Add(GetSource("Sample.txt"));
        writer.Save(dest);
        var first = writer.LastBackupPath;
        writer.Save(dest);
        return (dir, dest, first, writer.LastBackupPath, [.. writer.BackupPaths]);
    }

    /// <summary>
    /// 8 KiB の乱数ファイル 3 つ (非圧縮) を 7z で保存し、volumeSize ごとに分割する。
    /// 書庫は 24 KiB 強になるため、ボリュームは 3 つに収まらず、volumeSize が 8 KiB なら 4 つになる。
    /// 入力は <c>{name}\src</c>、出力は <c>{name}\dest\out.7z.NNN</c> に置く。
    /// </summary>
    private string SaveInVolumes(string name, bool flushToDisk, int volumeSize)
    {
        var source = Get(name, "src");
        Io.CreateDirectory(source);
        var random = new Random(42);
        for (var i = 0; i < 3; i++)
        {
            var bytes = new byte[ChunkSize];
            random.NextBytes(bytes);
            File.WriteAllBytes(Io.Combine(source, $"chunk{i}.bin"), bytes);
        }

        var dest = Get(name, "dest", "out.7z");
        var option = new CompressionOption
        {
            CompressionLevel = CompressionLevel.Fast,
            VolumeSize       = volumeSize,
            FlushToDisk      = flushToDisk,
        };
        using var writer = new ArchiveWriter(Format.SevenZip, option);
        writer.Add(source, "src");
        writer.Save(dest);
        return dest;
    }

    private static string[] VolumesOf(string dest) => Sorted(Directory.GetFiles(
        Io.GetDirectoryName(dest), Path.GetFileName(dest) + ".*"));

    /// <summary>フォルダー直下のファイルを「名前:SHA-256」の一覧にする。</summary>
    private static string[] HashesOf(string dir) => [.. Sorted(Directory.GetFiles(dir)).Select(e =>
        $"{Path.GetFileName(e)}:{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(e)))}")];

    private sealed class NonSeekableStream : MemoryStream
    {
        public override bool CanSeek => false;
    }

    #endregion
}
