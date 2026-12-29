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
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// ArchiveWriter / UpdatePlan / UpdateCallback の過去のレビュー指摘に対する回帰テスト。
/// 実ファイルを用意してから、Io.Configure で障害を注入する IoController へ差し替えるテストがある。
/// 標準実装への復帰は、基底 SourceFileFixture.Teardown の Io.Configure(new()) に任せる。
/// </summary>
[TestFixture]
internal class WriterRegressionTest : FileFixture
{
    #region 同じ名前の複数回の Add

    /// <summary>同じ名前を 2 回 Add して更新すると、既存の有無によらず最後の内容の 1 件だけになる。</summary>
    [TestCase("a.txt")]
    [TestCase("new.txt")]
    public void Update_WithTheSameNameAddedTwice_KeepsOnlyTheLast(string name)
    {
        var dir = Get(nameof(Update_WithTheSameNameAddedTwice_KeepsOnlyTheLast), name);
        var archive = CreateTwoEntryZip(dir);
        var first = Path.Combine(dir, "first.txt");
        var last = Path.Combine(dir, "last.txt");
        File.WriteAllText(first, "FIRST");
        File.WriteAllText(last, "LAST");
        var dest = Path.Combine(dir, "updated.zip");

        using (var writer = new ArchiveWriter(Format.Zip))
        {
            writer.Add(first, name);
            writer.Add(last, name);
            writer.Update(archive, dest);
        }

        Assert.That(ReadAll(dest)[name], Is.EqualTo("LAST"));
    }

    #endregion

    #region Save(Stream) / Update(Stream) の入力検証

    /// <summary>Save(Stream) は Tar と Password の組み合わせを InvalidOperationException で拒否する。</summary>
    [Test]
    public void Save_ByStreamATarWithAPassword_ThrowsInvalidOperationException()
    {
        using var output = new MemoryStream();
        using var writer = new ArchiveWriter(Format.Tar, new CompressionOption { Password = "password" });
        writer.Add(GetSource("Sample.txt"), "sample.txt");

        Assert.That(() => writer.Save(output), Throws.TypeOf<InvalidOperationException>());
    }

    /// <summary>Save(Stream) が Tar と Password の組み合わせを拒否したとき、出力先には何も書き込まない。</summary>
    [Test]
    public void Save_ByStreamATarWithAPassword_WritesNothing()
    {
        using var output = new MemoryStream();
        using var writer = new ArchiveWriter(Format.Tar, new CompressionOption { Password = "password" });
        writer.Add(GetSource("Sample.txt"), "sample.txt");

        Attempt(() => writer.Save(output));

        Assert.That(output.Length, Is.EqualTo(0));
    }

    /// <summary>Save(Stream) は負の ThreadCount を ArgumentOutOfRangeException で拒否する。</summary>
    [Test]
    public void Save_ByStreamWithANegativeThreadCount_ThrowsArgumentOutOfRangeException()
    {
        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { ThreadCount = -1 });
        using var output = new MemoryStream();

        Assert.That(() => writer.Save(output), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    /// <summary>Update(Stream) は負の ThreadCount を ArgumentOutOfRangeException で拒否する。</summary>
    [Test]
    public void Update_ByStreamWithANegativeThreadCount_ThrowsArgumentOutOfRangeException()
    {
        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { ThreadCount = -1 });
        using var output = new MemoryStream();
        using var source = new MemoryStream(File.ReadAllBytes(GetSource("Sample.zip")));

        Assert.That(() => writer.Update(source, output), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    /// <summary>Update(Stream) は VolumeSize を黙って無視せず、NotSupportedException にする。</summary>
    [Test]
    public void Update_ByStreamWithAVolumeSize_ThrowsNotSupportedException()
    {
        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { VolumeSize = 1024 });
        using var source = new MemoryStream(File.ReadAllBytes(GetSource("Sample.zip")));
        using var output = new MemoryStream();

        Assert.That(() => writer.Update(source, output), Throws.TypeOf<NotSupportedException>());
    }

    /// <summary>Update(Stream) は AtomicSave を黙って無視せず、NotSupportedException にする。</summary>
    [Test]
    public void Update_ByStreamWithAtomicSave_ThrowsNotSupportedException()
    {
        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { AtomicSave = true });
        using var source = new MemoryStream(File.ReadAllBytes(GetSource("Sample.zip")));
        using var output = new MemoryStream();

        Assert.That(() => writer.Update(source, output), Throws.TypeOf<NotSupportedException>());
    }

    /// <summary>Update(Stream) が VolumeSize を拒否したとき、出力先には何も書き込まない。</summary>
    [Test]
    public void Update_ByStreamWithAVolumeSize_WritesNothing()
    {
        Assert.That(LengthWrittenByRejectedUpdate(new CompressionOption { VolumeSize = 1024 }), Is.EqualTo(0));
    }

    /// <summary>Update(Stream) が AtomicSave を拒否したとき、出力先には何も書き込まない。</summary>
    [Test]
    public void Update_ByStreamWithAtomicSave_WritesNothing()
    {
        Assert.That(LengthWrittenByRejectedUpdate(new CompressionOption { AtomicSave = true }), Is.EqualTo(0));
    }

    #endregion

    #region Stream の所有権と FlushToDisk

    /// <summary>FileStream へ leaveOpen=false と FlushToDisk=true で保存すると、完了後に出力先が閉じられる。</summary>
    [TestCase(Format.Zip)]
    [TestCase(Format.Tar)]
    public void Save_ToAFileStreamWithLeaveOpenFalseAndFlush_ClosesTheDestination(Format format)
    {
        var (stream, _) = SaveToAFileStream(nameof(Save_ToAFileStreamWithLeaveOpenFalseAndFlush_ClosesTheDestination), format);

        Assert.That(stream.CanWrite, Is.False);
    }

    /// <summary>FileStream へ leaveOpen=false と FlushToDisk=true で保存しても、エントリが書き込まれる。</summary>
    [TestCase(Format.Zip)]
    [TestCase(Format.Tar)]
    public void Save_ToAFileStreamWithLeaveOpenFalseAndFlush_WritesTheEntry(Format format)
    {
        var (_, path) = SaveToAFileStream(nameof(Save_ToAFileStreamWithLeaveOpenFalseAndFlush_WritesTheEntry), format);

        Assert.That(NamesOf(path), Is.EqualTo(new[] { "sample.txt" }));
    }

    /// <summary>Tar を Stream へ leaveOpen=false で保存すると、完了後に出力先が閉じられる。</summary>
    [Test]
    public void Save_ATarToAStreamWithLeaveOpenFalse_ClosesTheDestination()
    {
        var output = new MemoryStream();
        using (var writer = new ArchiveWriter(Format.Tar))
        {
            writer.Add(GetSource("Sample.txt"), "sample.txt");
            writer.Save(output, null, leaveOpen: false);
        }

        Assert.That(output.CanRead, Is.False);
    }

    /// <summary>FileStream へ leaveDestOpen=false と FlushToDisk=true で更新すると、完了後に出力先が閉じられる。</summary>
    [Test]
    public void Update_ToAFileStreamWithLeaveDestOpenFalseAndFlush_ClosesTheDestination()
    {
        var (_, dest, _) = UpdateToAFileStream(nameof(Update_ToAFileStreamWithLeaveDestOpenFalseAndFlush_ClosesTheDestination));

        Assert.That(dest.CanWrite, Is.False);
    }

    /// <summary>leaveSourceOpen=true なら、更新後も入力元は開いたままになる。</summary>
    [Test]
    public void Update_ToAFileStreamWithLeaveSourceOpenTrue_KeepsTheSourceOpen()
    {
        var (source, _, _) = UpdateToAFileStream(nameof(Update_ToAFileStreamWithLeaveSourceOpenTrue_KeepsTheSourceOpen));

        Assert.That(source.CanRead, Is.True);
    }

    /// <summary>FileStream へ更新しても、入力元のエントリがそのまま書き込まれる。</summary>
    [Test]
    public void Update_ToAFileStreamWithLeaveDestOpenFalseAndFlush_WritesTheSourceEntries()
    {
        var (_, _, path) = UpdateToAFileStream(nameof(Update_ToAFileStreamWithLeaveDestOpenFalseAndFlush_WritesTheSourceEntries));

        Assert.That(NamesOf(path), Is.EqualTo(NamesOf(GetSource("Sample.zip"))));
    }

    /// <summary>入力元と出力先が同じ Stream でも、どちらかが false なら 1 回だけ閉じ、両方 true なら開いたままにする。</summary>
    [TestCase(true, true, true)]
    [TestCase(false, true, false)]
    [TestCase(true, false, false)]
    [TestCase(false, false, false)]
    public void Update_OfASingleStream_HonorsLeaveOpenFlags(bool leaveSource, bool leaveDest, bool expectOpen)
    {
        var stream = new MemoryStream();
        stream.Write(File.ReadAllBytes(GetSource("Sample.zip")));
        stream.Position = 0;

        using (var writer = new ArchiveWriter(Format.Zip))
        {
            writer.Update(stream, stream, leaveSourceOpen: leaveSource, leaveDestOpen: leaveDest);
        }

        Assert.That(stream.CanRead, Is.EqualTo(expectOpen));
    }

    #endregion

    #region LastTempPath / LastBackupPath は今回の操作の値になる

    /// <summary>前回の操作が .bak を残していても、.bak を作らない次の操作の後には LastBackupPath が null になる。</summary>
    [TestCase("SavePath")]
    [TestCase("SaveStream")]
    [TestCase("UpdateStream")]
    public void AnOperationWithoutABackup_ClearsAStaleLastBackupPath(string operation)
    {
        var dir  = Get(nameof(AnOperationWithoutABackup_ClearsAStaleLastBackupPath), operation);
        var dest = Path.Combine(dir, "self.zip");
        Directory.CreateDirectory(dir);
        File.Copy(GetSource("Sample.zip"), dest);

        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { KeepBackupOnUpdate = true });
        writer.Add(GetSource("Sample.txt"), "sample.txt");
        writer.Update(dest, dest);

        RunOperation(writer, operation, Path.Combine(dir, "next.zip"));

        Assert.That(writer.LastBackupPath, Is.Null);
    }

    /// <summary>前回の失敗で tmp が残っていても、tmp を作らない次の操作の後には LastTempPath が null になる。</summary>
    [TestCase("SavePath")]
    [TestCase("SaveStream")]
    [TestCase("UpdateStream")]
    public void AnOperationWithoutATempFile_ClearsAStaleLastTempPath(string operation)
    {
        var dir  = Get(nameof(AnOperationWithoutATempFile_ClearsAStaleLastTempPath), operation);
        var dest = Path.Combine(dir, "self.zip");
        Directory.CreateDirectory(dir);
        File.Copy(GetSource("Sample.zip"), dest);

        using var writer = new ArchiveWriter(Format.Zip);
        writer.Add(GetSource("Sample.txt"), "sample.txt");
        FailToUpdateItself(writer, dest, restoreFails: false, deleteFails: true);

        RunOperation(writer, operation, Path.Combine(dir, "next.zip"));

        Assert.That(writer.LastTempPath, Is.Null);
    }

    #endregion

    #region Add の列挙失敗

    /// <summary>列挙がアクセス拒否で失敗したディレクトリは、SkipInaccessibleFiles=true なら FileSkipped で通知する。</summary>
    [Test]
    public void Add_ADirectoryWhoseEnumerationIsDenied_RaisesFileSkippedForIt()
    {
        var (skipped, _, denied) = SaveWithADeniedDirectory(nameof(Add_ADirectoryWhoseEnumerationIsDenied_RaisesFileSkippedForIt));

        Assert.That(skipped.Select(e => e.FullName), Is.EqualTo(new[] { denied }));
    }

    /// <summary>FileSkipped は、列挙の失敗理由として UnauthorizedAccessException を通知する。</summary>
    [Test]
    public void Add_ADirectoryWhoseEnumerationIsDenied_ReportsTheAccessError()
    {
        var (skipped, _, _) = SaveWithADeniedDirectory(nameof(Add_ADirectoryWhoseEnumerationIsDenied_ReportsTheAccessError));

        Assert.That(skipped.Select(e => e.Reason.GetType()), Is.EqualTo(new[] { typeof(UnauthorizedAccessException) }));
    }

    /// <summary>列挙が失敗したディレクトリだけを除外し、残りのファイルは保存する。</summary>
    [Test]
    public void Add_ADirectoryWhoseEnumerationIsDenied_SavesTheOtherFiles()
    {
        var (_, dest, _) = SaveWithADeniedDirectory(nameof(Add_ADirectoryWhoseEnumerationIsDenied_SavesTheOtherFiles));

        Assert.That(NamesOf(dest), Is.EqualTo(new[] { "src", @"src\ok.txt" }));
    }

    /// <summary>SkipInaccessibleFiles=false なら、列挙の失敗を AccessException にする。</summary>
    [Test]
    public void Add_ADirectoryWhoseEnumerationIsDeniedWithoutSkipping_ThrowsAccessException()
    {
        var (error, _) = AddADeniedDirectory(nameof(Add_ADirectoryWhoseEnumerationIsDeniedWithoutSkipping_ThrowsAccessException));

        Assert.That(error, Is.TypeOf<AccessException>());
    }

    /// <summary>AccessException は、元の UnauthorizedAccessException を内側の例外に持つ。</summary>
    [Test]
    public void Add_ADirectoryWhoseEnumerationIsDeniedWithoutSkipping_WrapsTheAccessError()
    {
        var (error, _) = AddADeniedDirectory(nameof(Add_ADirectoryWhoseEnumerationIsDeniedWithoutSkipping_WrapsTheAccessError));

        Assert.That(error.InnerException, Is.TypeOf<UnauthorizedAccessException>());
    }

    /// <summary>失敗した Add が途中まで登録したアイテムは残らず、それ以前に追加したアイテムだけを保存する。</summary>
    [Test]
    public void Add_ADirectoryWhoseEnumerationIsDeniedWithoutSkipping_RollsBackThePartialItems()
    {
        var (_, dest) = AddADeniedDirectory(nameof(Add_ADirectoryWhoseEnumerationIsDeniedWithoutSkipping_RollsBackThePartialItems));

        Assert.That(NamesOf(dest), Is.EqualTo(new[] { "kept.txt" }));
    }

    #endregion

    #region Update(Stream) の rename

    /// <summary>rename 先に Add したパスがあると、Add のデータだけが 1 つ出力される。</summary>
    [Test]
    public void Update_ARenameOntoAnAddedPath_OutputsThePathOnce()
    {
        var output = UpdateARenameOntoAnAddedPath(nameof(Update_ARenameOntoAnAddedPath_OutputsThePathOnce));

        Assert.That(NamesOf(output).Order(StringComparer.Ordinal), Is.EqualTo(new[] { "b.txt", "x.txt" }));
    }

    /// <summary>rename 先に Add したパスがあると、そのパスの内容は Add したデータで置き換わる。</summary>
    [Test]
    public void Update_ARenameOntoAnAddedPath_AddWins()
    {
        var output = UpdateARenameOntoAnAddedPath(nameof(Update_ARenameOntoAnAddedPath_AddWins));

        Assert.That(ReadAll(output), Is.EqualTo(new Dictionary<string, string> { ["x.txt"] = "ADDED", ["b.txt"] = "B" }));
    }

    /// <summary>rename 先が保持するエントリと衝突すると、renameMap の ArgumentException で拒否する。</summary>
    /// <remarks>大文字小文字の違いと衝突の判定は UpdatePlanTest が覆うため、ここは Update(Stream) への配線だけを確かめる。</remarks>
    [Test]
    public void Update_ARenameCollidingWithAKeptEntry_ThrowsArgumentExceptionForTheRenameMap()
    {
        var dir = Get(nameof(Update_ARenameCollidingWithAKeptEntry_ThrowsArgumentExceptionForTheRenameMap));
        var archive = CreateTwoEntryZip(dir);
        using var source = new MemoryStream(File.ReadAllBytes(archive));
        using var dest = new MemoryStream();
        using var writer = new ArchiveWriter(Format.Zip);
        var map = new Dictionary<int, string> { [IndexOf(archive, "a.txt")] = "b.txt" };

        Assert.That(() => writer.Update(source, dest, map),
            Throws.TypeOf<ArgumentException>().With.Property(nameof(ArgumentException.ParamName)).EqualTo("renameMap"));
    }

    /// <summary>範囲外の renameMap キーは、renameMap の ArgumentOutOfRangeException で拒否する。</summary>
    /// <remarks>負のキーと境界の判定は UpdatePlanTest が覆うため、ここは Update(Stream) への配線だけを確かめる。</remarks>
    [Test]
    public void Update_ARenameKeyBeyondTheLastIndex_ThrowsOutOfRangeForTheRenameMap()
    {
        var dir = Get(nameof(Update_ARenameKeyBeyondTheLastIndex_ThrowsOutOfRangeForTheRenameMap));
        var archive = CreateTwoEntryZip(dir);
        using var source = new MemoryStream(File.ReadAllBytes(archive));
        using var dest = new MemoryStream();
        using var writer = new ArchiveWriter(Format.Zip);
        var map = new Dictionary<int, string> { [2] = "x.txt" };

        Assert.That(() => writer.Update(source, dest, map),
            Throws.TypeOf<ArgumentOutOfRangeException>().With.Property(nameof(ArgumentException.ParamName)).EqualTo("renameMap"));
    }

    /// <summary>同一 Stream の更新が範囲外の renameMap キーで拒否されても、書庫のバイト列は変わらない (書き戻しに届かない)。</summary>
    [Test]
    public void Update_InPlaceWithARenameKeyBeyondTheLastIndex_LeavesTheArchiveUnchanged()
    {
        var dir = Get(nameof(Update_InPlaceWithARenameKeyBeyondTheLastIndex_LeavesTheArchiveUnchanged));
        var archive = CreateTwoEntryZip(dir);
        var before = File.ReadAllBytes(archive);
        using var stream = new MemoryStream();
        stream.Write(before);
        using var writer = new ArchiveWriter(Format.Zip);

        Assert.Catch(() => writer.Update(stream, stream, new Dictionary<int, string> { [2] = "x.txt" }));

        Assert.That(stream.ToArray(), Is.EqualTo(before));
    }

    /// <summary>互いの名前の入れ替え (a → b、b → a) は、出力上重複しないため許可される。</summary>
    [Test]
    public void Update_ASwapOfTwoNames_ExchangesTheContents()
    {
        var dir = Get(nameof(Update_ASwapOfTwoNames_ExchangesTheContents));
        var archive = CreateTwoEntryZip(dir);

        var output = UpdateWithRename(archive, map =>
        {
            map["a.txt"] = "b.txt";
            map["b.txt"] = "a.txt";
        }, _ => { });

        Assert.That(ReadAll(output), Is.EqualTo(new Dictionary<string, string> { ["a.txt"] = "B", ["b.txt"] = "A" }));
    }

    #endregion

    #region rename したエントリの属性と時刻

    /// <summary>rename したファイルエントリは、IsDirectory・最終更新日時・属性を元のエントリから引き継ぐ。</summary>
    [TestCase(Format.Zip)]
    [TestCase(Format.SevenZip)]
    public void Update_ARenamedFile_KeepsTheOriginalProperties(Format format)
    {
        var (original, renamed) = RenameADirectoryAndAFile(nameof(Update_ARenamedFile_KeepsTheOriginalProperties), format);

        Assert.That(renamed["f2.txt"], Is.EqualTo(original["f.txt"]));
    }

    /// <summary>rename したディレクトリエントリは、IsDirectory・最終更新日時・属性を元のエントリから引き継ぐ。</summary>
    [TestCase(Format.Zip)]
    [TestCase(Format.SevenZip)]
    public void Update_ARenamedDirectory_KeepsTheOriginalProperties(Format format)
    {
        var (original, renamed) = RenameADirectoryAndAFile(nameof(Update_ARenamedDirectory_KeepsTheOriginalProperties), format);

        Assert.That(renamed["d2"], Is.EqualTo(original["d"]));
    }

    /// <summary>元の書庫は、ファイルの最終更新日時と属性を保持している (引き継ぎの確認が空振りしない前提)。</summary>
    [TestCase(Format.Zip)]
    [TestCase(Format.SevenZip)]
    public void Update_TheOriginalFileEntry_HoldsTheTimeAndTheAttributes(Format format)
    {
        var (original, _) = RenameADirectoryAndAFile(nameof(Update_TheOriginalFileEntry_HoldsTheTimeAndTheAttributes), format);

        Assert.That(original["f.txt"],
            Is.EqualTo(new EntryProperties(false, new DateTime(2020, 1, 2, 3, 4, 6), FileAttributes.Hidden | FileAttributes.Archive)));
    }

    /// <summary>元の書庫は、ディレクトリを IsDirectory として保持している (引き継ぎの確認が空振りしない前提)。</summary>
    [TestCase(Format.Zip)]
    [TestCase(Format.SevenZip)]
    public void Update_TheOriginalDirectoryEntry_IsADirectory(Format format)
    {
        var (original, _) = RenameADirectoryAndAFile(nameof(Update_TheOriginalDirectoryEntry_IsADirectory), format);

        Assert.That(original["d"].IsDirectory, Is.True);
    }

    #endregion

    #region AtomicSave と圧縮 Tar の内包名

    /// <summary>AtomicSave でも、圧縮 Tar の内包名は tmp ではなく最終 dest から導く。</summary>
    [TestCase(CompressionMethod.GZip, "tar.gz")]
    [TestCase(CompressionMethod.BZip2, "tar.bz2")]
    [TestCase(CompressionMethod.XZ, "tar.xz")]
    public void Save_AnAtomicCompressedTar_UsesTheDestinationInnerName(CompressionMethod method, string ext)
    {
        var dir  = Get(nameof(Save_AnAtomicCompressedTar_UsesTheDestinationInnerName), method.ToString());
        var dest = Path.Combine(dir, $"atomic.{ext}");

        SaveACompressedTar(dest, method, atomic: true);

        Assert.That(InnerName(dest), Is.EqualTo("atomic.tar"));
    }

    /// <summary>AtomicSave でない圧縮 Tar の内包名は、dest のベース名から導く (AtomicSave と同じ規則)。</summary>
    [TestCase(CompressionMethod.GZip, "tar.gz")]
    [TestCase(CompressionMethod.BZip2, "tar.bz2")]
    [TestCase(CompressionMethod.XZ, "tar.xz")]
    public void Save_ACompressedTarWithoutAtomicSave_UsesTheDestinationInnerName(CompressionMethod method, string ext)
    {
        var dir  = Get(nameof(Save_ACompressedTarWithoutAtomicSave_UsesTheDestinationInnerName), method.ToString());
        var dest = Path.Combine(dir, $"control.{ext}");

        SaveACompressedTar(dest, method, atomic: false);

        Assert.That(InnerName(dest), Is.EqualTo("control.tar"));
    }

    #endregion

    #region AtomicSave の移動失敗

    /// <summary>既存の dest がある AtomicSave で最後の移動に失敗すると、移動の失敗をそのまま投げる。</summary>
    [Test]
    public void Save_OverAnExistingFileWhenTheFinalMoveFails_ThrowsTheMoveError()
    {
        var result = SaveAtomically(nameof(Save_OverAnExistingFileWhenTheFinalMoveFails_ThrowsTheMoveError), existing: true);

        Assert.That(result.Error, Is.TypeOf<IOException>().And.Message.EqualTo("move failed"));
    }

    /// <summary>既存の dest がある AtomicSave で最後の移動に失敗すると、退避した元の dest を戻す。</summary>
    [Test]
    public void Save_OverAnExistingFileWhenTheFinalMoveFails_RestoresTheOriginal()
    {
        var result = SaveAtomically(nameof(Save_OverAnExistingFileWhenTheFinalMoveFails_RestoresTheOriginal), existing: true);

        Assert.That(File.ReadAllBytes(result.Dest), Is.EqualTo(result.Original));
    }

    /// <summary>既存の dest がある AtomicSave で最後の移動に失敗すると、tmp を削除して dest だけが残る。</summary>
    [Test]
    public void Save_OverAnExistingFileWhenTheFinalMoveFails_LeavesOnlyTheDestination()
    {
        var result = SaveAtomically(nameof(Save_OverAnExistingFileWhenTheFinalMoveFails_LeavesOnlyTheDestination), existing: true);

        Assert.That(FilesOf(result.Dir), Is.EqualTo(new[] { result.Dest }));
    }

    /// <summary>既存の dest がある AtomicSave で最後の移動に失敗し、復元できたなら、LastTempPath と LastBackupPath は null になる。</summary>
    [Test]
    public void Save_OverAnExistingFileWhenTheFinalMoveFails_LeavesNoRecordedPaths()
    {
        var result = SaveAtomically(nameof(Save_OverAnExistingFileWhenTheFinalMoveFails_LeavesNoRecordedPaths), existing: true);

        Assert.That((result.LastTempPath, result.LastBackupPath), Is.EqualTo(((string)null, (string)null)));
    }

    /// <summary>新規の dest への AtomicSave で最後の移動に失敗すると、tmp を削除して何も残らない。</summary>
    [Test]
    public void Save_ToANewFileWhenTheFinalMoveFails_LeavesNoFiles()
    {
        var result = SaveAtomically(nameof(Save_ToANewFileWhenTheFinalMoveFails_LeavesNoFiles), existing: false);

        Assert.That(FilesOf(result.Dir), Is.Empty);
    }

    /// <summary>最後の移動と元の dest の復元がどちらも失敗すると、ArchiveUpdateException に dest を OriginalPath として載せる。</summary>
    [Test]
    public void Save_WhenTheRestoreAlsoFails_ThrowsAnArchiveUpdateExceptionForTheDestination()
    {
        var result = SaveAtomically(nameof(Save_WhenTheRestoreAlsoFails_ThrowsAnArchiveUpdateExceptionForTheDestination),
            existing: true, restoreFails: true);

        Assert.That(result.Error,
            Is.TypeOf<ArchiveUpdateException>().With.Property(nameof(ArchiveUpdateException.OriginalPath)).EqualTo(result.Dest));
    }

    /// <summary>復元に失敗したとき、ArchiveUpdateException の BackupPath は dest と同じフォルダーの GUID.bak になる。</summary>
    [Test]
    public void Save_WhenTheRestoreAlsoFails_TheBackupPathHasTheGeneratedShape()
    {
        var result = SaveAtomically(nameof(Save_WhenTheRestoreAlsoFails_TheBackupPathHasTheGeneratedShape),
            existing: true, restoreFails: true);

        Assert.That(((ArchiveUpdateException)result.Error).BackupPath, Does.Match(GeneratedPath(result.Dir, @"\.bak")));
    }

    /// <summary>復元に失敗したとき、BackupPath の .bak には元の dest の内容が残っている。</summary>
    [Test]
    public void Save_WhenTheRestoreAlsoFails_TheBackupHoldsTheOriginal()
    {
        var result = SaveAtomically(nameof(Save_WhenTheRestoreAlsoFails_TheBackupHoldsTheOriginal),
            existing: true, restoreFails: true);

        Assert.That(File.ReadAllBytes(((ArchiveUpdateException)result.Error).BackupPath), Is.EqualTo(result.Original));
    }

    /// <summary>復元に失敗したとき、ArchiveUpdateException の内側の例外は復元の失敗になる。</summary>
    [Test]
    public void Save_WhenTheRestoreAlsoFails_TheInnerErrorIsTheRestoreError()
    {
        var result = SaveAtomically(nameof(Save_WhenTheRestoreAlsoFails_TheInnerErrorIsTheRestoreError),
            existing: true, restoreFails: true);

        Assert.That(result.Error.InnerException, Is.TypeOf<IOException>().And.Message.EqualTo("restore failed"));
    }

    /// <summary>復元に失敗したとき、完成した新しい書庫は tmp のまま残し、.bak と併せて 2 ファイルだけが残る。</summary>
    [Test]
    public void Save_WhenTheRestoreAlsoFails_KeepsTheNewArchiveAsTheTempFile()
    {
        var result = SaveAtomically(nameof(Save_WhenTheRestoreAlsoFails_KeepsTheNewArchiveAsTheTempFile),
            existing: true, restoreFails: true);

        Assert.That(FilesOf(result.Dir),
            Is.EqualTo(Sorted(((ArchiveUpdateException)result.Error).BackupPath, result.LastTempPath)));
    }

    /// <summary>復元に失敗したとき、LastTempPath は dest と同じフォルダーの GUID.zip.tmp になる。</summary>
    [Test]
    public void Save_WhenTheRestoreAlsoFails_LastTempPathHasTheGeneratedShape()
    {
        var result = SaveAtomically(nameof(Save_WhenTheRestoreAlsoFails_LastTempPathHasTheGeneratedShape),
            existing: true, restoreFails: true);

        Assert.That(result.LastTempPath, Does.Match(GeneratedPath(result.Dir, @"\.zip\.tmp")));
    }

    /// <summary>最後の移動と tmp の削除がどちらも失敗すると、削除できなかった tmp だけが残る。</summary>
    [Test]
    public void Save_WhenTheMoveAndTheTempDeletionFail_LeavesOnlyTheUndeletedTempFile()
    {
        var result = SaveAtomically(nameof(Save_WhenTheMoveAndTheTempDeletionFail_LeavesOnlyTheUndeletedTempFile),
            existing: false, deleteFails: true);

        Assert.That(FilesOf(result.Dir), Is.EqualTo(new[] { result.LastTempPath }));
    }

    /// <summary>最後の移動と tmp の削除がどちらも失敗すると、LastTempPath は dest と同じフォルダーの GUID.zip.tmp になる。</summary>
    [Test]
    public void Save_WhenTheMoveAndTheTempDeletionFail_LastTempPathHasTheGeneratedShape()
    {
        var result = SaveAtomically(nameof(Save_WhenTheMoveAndTheTempDeletionFail_LastTempPathHasTheGeneratedShape),
            existing: false, deleteFails: true);

        Assert.That(result.LastTempPath, Does.Match(GeneratedPath(result.Dir, @"\.zip\.tmp")));
    }

    #endregion

    #region 自己更新の移動失敗

    /// <summary>自己更新で最後の移動と復元がどちらも失敗すると、ArchiveUpdateException に書庫を OriginalPath として載せる。</summary>
    [Test]
    public void Update_WhenTheRestoreAlsoFails_ThrowsAnArchiveUpdateExceptionForTheArchive()
    {
        var result = UpdateItselfWithFailures(nameof(Update_WhenTheRestoreAlsoFails_ThrowsAnArchiveUpdateExceptionForTheArchive),
            restoreFails: true, deleteFails: false);

        Assert.That(result.Error,
            Is.TypeOf<ArchiveUpdateException>().With.Property(nameof(ArchiveUpdateException.OriginalPath)).EqualTo(result.Dest));
    }

    /// <summary>復元に失敗した ArchiveUpdateException の内側には、移動の失敗と復元の失敗が、この順に入る。</summary>
    [Test]
    public void Update_WhenTheRestoreAlsoFails_TheInnerErrorHoldsBothFailures()
    {
        var result = UpdateItselfWithFailures(nameof(Update_WhenTheRestoreAlsoFails_TheInnerErrorHoldsBothFailures),
            restoreFails: true, deleteFails: false);

        Assert.That((result.Error.InnerException as AggregateException)?.InnerExceptions.Select(e => e.Message),
            Is.EqualTo(new[] { "move failed", "restore failed" }));
    }

    /// <summary>復元に失敗したとき、.bak と完成した新しい書庫 (tmp) の 2 ファイルだけが残る。</summary>
    [Test]
    public void Update_WhenTheRestoreAlsoFails_KeepsTheBackupAndTheNewArchive()
    {
        var result = UpdateItselfWithFailures(nameof(Update_WhenTheRestoreAlsoFails_KeepsTheBackupAndTheNewArchive),
            restoreFails: true, deleteFails: false);

        Assert.That(FilesOf(result.Dir),
            Is.EqualTo(Sorted(((ArchiveUpdateException)result.Error).BackupPath, result.LastTempPath)));
    }

    /// <summary>復元に失敗したとき、LastTempPath は書庫と同じフォルダーの GUID.zip になる。</summary>
    [Test]
    public void Update_WhenTheRestoreAlsoFails_LastTempPathHasTheGeneratedShape()
    {
        var result = UpdateItselfWithFailures(nameof(Update_WhenTheRestoreAlsoFails_LastTempPathHasTheGeneratedShape),
            restoreFails: true, deleteFails: false);

        Assert.That(result.LastTempPath, Does.Match(GeneratedPath(result.Dir, @"\.zip")));
    }

    /// <summary>自己更新で最後の移動に失敗し、tmp の削除にも失敗すると、LastTempPath は書庫と同じフォルダーの GUID.zip になる。</summary>
    [Test]
    public void Update_WhenTheMoveAndTheTempDeletionFail_LastTempPathHasTheGeneratedShape()
    {
        var result = UpdateItselfWithFailures(nameof(Update_WhenTheMoveAndTheTempDeletionFail_LastTempPathHasTheGeneratedShape),
            restoreFails: false, deleteFails: true);

        Assert.That(result.LastTempPath, Does.Match(GeneratedPath(result.Dir, @"\.zip")));
    }

    #endregion

    #region 移動成功後のメタデータ再設定の失敗

    /// <summary>tmp から dest への移動後に時刻の再設定が失敗しても、新しいエントリを保存した成功として扱う。</summary>
    [Test]
    public void Save_AtomicallyWhenTheMetadataRestoreFails_StoresTheNewEntry()
    {
        var result = SaveAtomicallyWithAMetadataFailure(nameof(Save_AtomicallyWhenTheMetadataRestoreFails_StoresTheNewEntry));

        Assert.That(NamesOf(result.Dest), Is.EqualTo(new[] { "new.txt" }));
    }

    /// <summary>移動後の時刻再設定が失敗しても、退避した .bak を LastBackupPath で報告する。</summary>
    [Test]
    public void Save_AtomicallyWhenTheMetadataRestoreFails_ReportsTheBackup()
    {
        var result = SaveAtomicallyWithAMetadataFailure(nameof(Save_AtomicallyWhenTheMetadataRestoreFails_ReportsTheBackup));

        Assert.That(result.LastBackupPath, Does.Match(GeneratedPath(result.Dir, @"\.bak")));
    }

    /// <summary>移動後の時刻再設定が失敗しても、LastBackupPath の .bak には元のエントリが残る。</summary>
    [Test]
    public void Save_AtomicallyWhenTheMetadataRestoreFails_KeepsTheOriginalInTheBackup()
    {
        var result = SaveAtomicallyWithAMetadataFailure(nameof(Save_AtomicallyWhenTheMetadataRestoreFails_KeepsTheOriginalInTheBackup));

        Assert.That(NamesOf(result.LastBackupPath), Is.EqualTo(new[] { "old.txt" }));
    }

    /// <summary>移動後の時刻再設定が失敗しても、tmp は残らず LastTempPath は null になる。</summary>
    [Test]
    public void Save_AtomicallyWhenTheMetadataRestoreFails_LeavesNoTempPath()
    {
        var result = SaveAtomicallyWithAMetadataFailure(nameof(Save_AtomicallyWhenTheMetadataRestoreFails_LeavesNoTempPath));

        Assert.That(result.LastTempPath, Is.Null);
    }

    /// <summary>dest から .bak への退避後に時刻の再設定が失敗しても、更新を続けて dest へ新しいエントリを保存する。</summary>
    [Test]
    public void Update_WhenTheMetadataRestoreFailsWhileBackingUp_StoresTheNewEntry()
    {
        var result = UpdateItselfWithAMetadataFailureOnTheBackup(nameof(Update_WhenTheMetadataRestoreFailsWhileBackingUp_StoresTheNewEntry));

        Assert.That(NamesOf(result.Dest), Is.EqualTo(NamesOf(GetSource("Sample.zip")).Append("added.txt")));
    }

    /// <summary>退避後の時刻再設定が失敗しても、退避した .bak を LastBackupPath で報告する。</summary>
    [Test]
    public void Update_WhenTheMetadataRestoreFailsWhileBackingUp_ReportsTheBackup()
    {
        var result = UpdateItselfWithAMetadataFailureOnTheBackup(nameof(Update_WhenTheMetadataRestoreFailsWhileBackingUp_ReportsTheBackup));

        Assert.That(result.LastBackupPath, Does.Match(GeneratedPath(result.Dir, @"\.bak")));
    }

    /// <summary>退避後の時刻再設定が失敗しても、LastBackupPath の .bak には元の書庫のエントリが残る。</summary>
    [Test]
    public void Update_WhenTheMetadataRestoreFailsWhileBackingUp_KeepsTheOriginalInTheBackup()
    {
        var result = UpdateItselfWithAMetadataFailureOnTheBackup(nameof(Update_WhenTheMetadataRestoreFailsWhileBackingUp_KeepsTheOriginalInTheBackup));

        Assert.That(NamesOf(result.LastBackupPath), Is.EqualTo(NamesOf(GetSource("Sample.zip"))));
    }

    #endregion

    #region 保存時のリンク追跡の拒否

    /// <summary>Add 後にパスを開くと別のファイルへ到達する状態になったら、SkipInaccessibleFiles=true でも保存を拒否する。</summary>
    [Test]
    public void Save_WhenTheOpenedFileDiffersFromThePath_RefusesToArchive()
    {
        var result = SaveWhileTheOpenFollowsALink(nameof(Save_WhenTheOpenedFileDiffersFromThePath_RefusesToArchive));

        Assert.That(
            Flatten(result.Error).OfType<IOException>().Select(e => e.Message),
            Does.Contain($"Refusing to archive '{Path.GetFullPath(result.Target)}' because the opened file is not the file at that path " +
                         "(it may have been replaced by a link after it was added)."));
    }

    /// <summary>保存中に検出したリンク追跡は、SkipInaccessibleFiles=true でもスキップへ変換しない。</summary>
    [Test]
    public void Save_WhenTheOpenedFileDiffersFromThePath_DoesNotSkipTheFile()
    {
        var result = SaveWhileTheOpenFollowsALink(nameof(Save_WhenTheOpenedFileDiffersFromThePath_DoesNotSkipTheFile));

        Assert.That(result.Skipped, Is.Empty);
    }

    /// <summary>
    /// Add 後にファイルが junction へ差し替えられたら、SkipInaccessibleFiles=true でも保存に失敗する。
    /// ディレクトリ (junction) は通常のオープンが OS に拒否されるため、SevenZipException の原因は UnauthorizedAccessException になる。
    /// </summary>
    [Test]
    public void Save_AFileReplacedByAJunction_FailsWithTheAccessError()
    {
        var result = SaveAfterReplacingTheFileWithAJunction(nameof(Save_AFileReplacedByAJunction_FailsWithTheAccessError));

        Assert.That(Flatten(result.Error).Select(e => e.GetType()),
            Is.EqualTo(new[] { typeof(SevenZipException), typeof(UnauthorizedAccessException) }));
    }

    /// <summary>junction へ差し替えられたファイルは、SkipInaccessibleFiles=true でもスキップへ変換しない。</summary>
    [Test]
    public void Save_AFileReplacedByAJunction_DoesNotSkipTheFile()
    {
        var result = SaveAfterReplacingTheFileWithAJunction(nameof(Save_AFileReplacedByAJunction_DoesNotSkipTheFile));

        Assert.That(result.Skipped, Is.Empty);
    }

    #endregion

    #region 圧縮イベントとエントリの対応

    /// <summary>
    /// 7z / LZMA2 のマルチスレッド圧縮でも、各ファイルの FileCompressing と FileCompressed が、
    /// 同じエントリ (Index と Target の組) で、ファイルごとに交互に 1 回ずつ発火する。
    /// </summary>
    /// <remarks>
    /// 7-Zip は GetStream / SetOperationResult を直列に呼ぶが、LZMA2 のブロック MT では SetOperationResult(k) が
    /// k+1 を開くスレッドから届く。処理中のインデックスを ThreadLocal に保持すると、FileCompressed の Target が null
    /// (Index=-1) になる。データは 1 MiB の同じ値で埋めたファイルで、LZMA2 の 1 ブロックと同じ大きさにし、
    /// 全ファイルでスレッドを跨ぐ。縮む内容なので速い。FileCompressing(k) と FileCompressed(k) が全て同じスレッドで
    /// 届いた場合は、この不具合を検出できない環境なので Inconclusive にする。
    /// </remarks>
    [Test]
    public void Save_SevenZipWithMultipleThreads_FiresEachFileEventPairInOrder()
    {
        var dir   = Get(nameof(Save_SevenZipWithMultipleThreads_FiresEachFileEventPairInOrder));
        var files = CreateSourceFiles(Path.Combine(dir, "src"), 8, 1024 * 1024);

        using var writer = new ArchiveWriter(Format.SevenZip, new CompressionOption
        {
            CompressionMethod = CompressionMethod.Lzma2,
            CompressionLevel  = CompressionLevel.Fast,
            ThreadCount       = 4,
        });
        foreach (var file in files) writer.Add(file, Path.GetFileName(file));
        var events = RecordFileEvents(writer);
        writer.Save(Path.Combine(dir, "out.7z"));

        Assert.That(events.Select(e => (e.Started, e.Index, e.Target)), Is.EqualTo(ExpectedFileEvents(files)));
        if (CountThreadSwitches(events) == 0)
        {
            Assert.Inconclusive("FileCompressing(k) と FileCompressed(k) が全て同じスレッドで届いたため、" +
                "スレッドを跨ぐ SetOperationResult の取り違えを検出できない。");
        }
    }

    /// <summary>
    /// ZIP (MT / ST)・Tar・GZip (単一エントリ) でも、各ファイルの FileCompressing と FileCompressed が、
    /// 同じエントリで交互に 1 回ずつ発火する。
    /// </summary>
    /// <remarks>
    /// 7-Zip 26.x は全形式で GetStream / SetOperationResult を直列化する (ZIP MT は同一 CriticalSection 内で
    /// GetStream 直後に SetOperationResult を呼ぶため、FileCompressed は入力を圧縮スレッドへ渡した時点を表す)。
    /// </remarks>
    [TestCase(Format.Zip,  4, 5)]
    [TestCase(Format.Zip,  1, 5)]
    [TestCase(Format.Tar,  1, 20)]
    [TestCase(Format.GZip, 1, 1)]
    public void Save_OtherFormats_FiresEachFileEventPairInOrder(Format format, int threads, int count)
    {
        var dir   = Get(nameof(Save_OtherFormats_FiresEachFileEventPairInOrder), $"{format}_{threads}");
        var files = CreateSourceFiles(Path.Combine(dir, "src"), count, 256 * 1024);

        using var writer = new ArchiveWriter(format, new CompressionOption
        {
            CompressionLevel = CompressionLevel.Fast,
            ThreadCount      = threads,
        });
        foreach (var file in files) writer.Add(file, Path.GetFileName(file));
        var events = RecordFileEvents(writer);
        writer.Save(Path.Combine(dir, "out.bin"));

        Assert.That(events.Select(e => (e.Started, e.Index, e.Target)), Is.EqualTo(ExpectedFileEvents(files)));
    }

    #endregion

    #region Implementations

    /// <summary>FileCompressing / FileCompressed の 1 件分の記録。</summary>
    private sealed record FileEventRecord(bool Started, int Index, string Target, int ThreadId);

    /// <summary>エントリの IsDirectory・最終更新日時・属性。</summary>
    private sealed record EntryProperties(bool IsDirectory, DateTime LastWriteTime, FileAttributes Attributes);

    /// <summary>AtomicSave の失敗後に確かめる、書庫・例外・LastTempPath / LastBackupPath の組。</summary>
    private sealed record FailureResult(string Dir, string Dest, byte[] Original, Exception Error,
        string LastTempPath, string LastBackupPath);

    /// <summary>書庫の保存先フォルダーに作られる GUID 名のパスを照合する正規表現を返す。</summary>
    private static string GeneratedPath(string dir, string extension) =>
        "^" + Regex.Escape(dir + Path.DirectorySeparatorChar) + "[0-9a-f]{32}" + extension + "$";

    /// <summary>フォルダー直下のファイルを、序数順の絶対パスで返す。</summary>
    private static string[] FilesOf(string dir) => Sorted(Directory.GetFiles(dir));

    private static string[] Sorted(params string[] paths) =>
        [.. paths.OrderBy(e => e, StringComparer.Ordinal)];

    /// <summary>失敗を握りつぶして実行する。失敗の確認は別のテストが持つ。</summary>
    private static void Attempt(Action action) => Capture(action);

    /// <summary>実行して、投げられた例外を返す (投げられなければ null)。</summary>
    private static Exception Capture(Action action)
    {
        try { action(); return null; }
        catch (Exception e) { return e; }
    }

    /// <summary>書庫のエントリ名を、書庫内の順で返す。</summary>
    private static List<string> NamesOf(string archive)
    {
        using var reader = new ArchiveReader(archive);
        return [.. reader.Items.Select(e => e.FullName)];
    }

    /// <summary>単一エントリ書庫 (gz / bz2 / xz) の内包名を返す。</summary>
    private static string InnerName(string archive)
    {
        using var reader = new ArchiveReader(archive);
        return reader.Items.Single().FullName;
    }

    /// <summary>書庫内パスからインデックスを返す。</summary>
    private static int IndexOf(string archive, string name)
    {
        using var reader = new ArchiveReader(archive);
        return reader.Items.Single(e => e.FullName == name).Index;
    }

    /// <summary>書庫を展開し、パス → 内容の辞書を返す。同名エントリがあれば辞書の作成で失敗する。</summary>
    private static Dictionary<string, string> ReadAll(string archive)
    {
        var outDir = archive + ".extracted";
        using var reader = new ArchiveReader(archive);
        var names = reader.Items.Select(e => e.FullName).ToList();
        reader.Save(outDir);
        return names.ToDictionary(n => n, n => File.ReadAllText(Path.Combine(outDir, n)),
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>a.txt ("A") と b.txt ("B") を持つ ZIP を作成する。</summary>
    private static string CreateTwoEntryZip(string dir)
    {
        Directory.CreateDirectory(dir);
        var a = Path.Combine(dir, "a-src.txt");
        var b = Path.Combine(dir, "b-src.txt");
        File.WriteAllText(a, "A");
        File.WriteAllText(b, "B");
        var archive = Path.Combine(dir, "source.zip");
        using var writer = new ArchiveWriter(Format.Zip);
        writer.Add(a, "a.txt");
        writer.Add(b, "b.txt");
        writer.Save(archive);
        return archive;
    }

    /// <summary>名前 → 新名前の指定で rename しつつ Update(Stream) し、結果を一時ファイルへ書き出す。</summary>
    private static string UpdateWithRename(string archive, Action<Dictionary<string, string>> rename,
        Action<ArchiveWriter> configure)
    {
        var byName = new Dictionary<string, string>();
        rename(byName);
        var map = byName.ToDictionary(kv => IndexOf(archive, kv.Key), kv => kv.Value);

        using var source = new MemoryStream(File.ReadAllBytes(archive));
        using var dest = new MemoryStream();
        using (var writer = new ArchiveWriter(Format.Zip))
        {
            configure(writer);
            writer.Update(source, dest, map);
        }

        var output = Path.Combine(Path.GetDirectoryName(archive)!, "updated.zip");
        File.WriteAllBytes(output, dest.ToArray());
        return output;
    }

    /// <summary>a → x.txt の rename と Add(..., "x.txt") を併用して更新し、結果の書庫を返す。</summary>
    private static string UpdateARenameOntoAnAddedPath(string dir)
    {
        var archive = CreateTwoEntryZip(dir);
        var added = Path.Combine(dir, "added.txt");
        File.WriteAllText(added, "ADDED");

        return UpdateWithRename(archive, map => map["a.txt"] = "x.txt", writer => writer.Add(added, "x.txt"));
    }

    /// <summary>Update(Stream) が拒否されたときに、出力先へ書き込まれた長さを返す。</summary>
    private long LengthWrittenByRejectedUpdate(CompressionOption option)
    {
        using var writer = new ArchiveWriter(Format.Zip, option);
        using var source = new MemoryStream(File.ReadAllBytes(GetSource("Sample.zip")));
        using var output = new MemoryStream();

        Attempt(() => writer.Update(source, output));

        return output.Length;
    }

    /// <summary>Sample.txt を FileStream へ leaveOpen=false と FlushToDisk=true で保存して、Stream とパスを返す。</summary>
    private (FileStream Stream, string Path) SaveToAFileStream(string name, Format format)
    {
        var path = Get(name, $"out-{format}.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var stream = File.Create(path);

        using var writer = new ArchiveWriter(format, new CompressionOption { FlushToDisk = true });
        writer.Add(GetSource("Sample.txt"), "sample.txt");
        writer.Save(stream, null, leaveOpen: false);
        return (stream, path);
    }

    /// <summary>Sample.zip を、leaveSourceOpen=true と leaveDestOpen=false で FileStream へ更新する。</summary>
    private (MemoryStream Source, FileStream Dest, string Path) UpdateToAFileStream(string name)
    {
        var path = Get(name, "out.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var source = new MemoryStream(File.ReadAllBytes(GetSource("Sample.zip")));
        var dest = File.Create(path);

        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { FlushToDisk = true });
        writer.Update(source, dest, leaveSourceOpen: true, leaveDestOpen: false);
        return (source, dest, path);
    }

    /// <summary>LastTempPath / LastBackupPath のリセットのテストで、実行する操作を切り替える。</summary>
    private void RunOperation(ArchiveWriter writer, string operation, string pathDest)
    {
        switch (operation)
        {
            case "SavePath":
                writer.Save(pathDest);
                break;
            case "SaveStream":
                using (var ms = new MemoryStream()) writer.Save(ms);
                break;
            case "UpdateStream":
                using (var src = new MemoryStream(File.ReadAllBytes(GetSource("Sample.zip"))))
                using (var dst = new MemoryStream())
                {
                    writer.Update(src, dst);
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }
    }

    /// <summary>書庫が自分自身を更新するときの tmp → dest の移動と、tmp の削除を失敗させる。</summary>
    private void FailToUpdateItself(ArchiveWriter writer, string dest, bool restoreFails, bool deleteFails)
    {
        Io.Configure(new MoveFailureController(dest, restoreFails, deleteFails));
        Attempt(() => writer.Update(dest, dest));
        Io.Configure(new());
    }

    /// <summary>Sample.zip を自己更新させ、移動・復元・tmp の削除の失敗を仕込んだ結果を返す。</summary>
    private FailureResult UpdateItselfWithFailures(string name, bool restoreFails, bool deleteFails)
    {
        var dir = Get(name);
        var archive = Path.Combine(dir, "self.zip");
        Directory.CreateDirectory(dir);
        File.Copy(GetSource("Sample.zip"), archive);
        var original = File.ReadAllBytes(archive);

        using var writer = new ArchiveWriter(Format.Zip);
        writer.Add(GetSource("Sample.txt"), "added.txt");
        Io.Configure(new MoveFailureController(archive, restoreFails, deleteFails));
        var error = Capture(() => writer.Update(archive, archive));
        Io.Configure(new());
        return new(dir, archive, original, error, writer.LastTempPath, writer.LastBackupPath);
    }

    /// <summary>
    /// AtomicSave で dest へ保存し、tmp → dest の移動 (と復元・tmp の削除) の失敗を仕込んだ結果を返す。
    /// existing が true なら、先に別の内容の dest を実ファイルで用意する。
    /// </summary>
    private FailureResult SaveAtomically(string name, bool existing, bool restoreFails = false, bool deleteFails = false)
    {
        var dir = Get(name);
        var dest = Path.Combine(dir, "out.zip");
        Directory.CreateDirectory(dir);
        byte[] original = null;
        if (existing)
        {
            using var first = new ArchiveWriter(Format.Zip);
            first.Add(GetSource("Sample.txt"), "old.txt");
            first.Save(dest);
            original = File.ReadAllBytes(dest);
        }

        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { AtomicSave = true });
        writer.Add(GetSource("Sample.txt"), "new.txt");
        Io.Configure(new MoveFailureController(dest, restoreFails, deleteFails));
        var error = Capture(() => writer.Save(dest));
        Io.Configure(new());
        return new(dir, dest, original, error, writer.LastTempPath, writer.LastBackupPath);
    }

    /// <summary>old.txt の dest を、AtomicSave と KeepBackupOnUpdate で new.txt へ上書きする。移動後の時刻再設定は失敗させる。</summary>
    private FailureResult SaveAtomicallyWithAMetadataFailure(string name)
    {
        var dir  = Get(name);
        var dest = Path.Combine(dir, "out.zip");
        Directory.CreateDirectory(dir);
        var options = new CompressionOption { AtomicSave = true, KeepBackupOnUpdate = true };
        using (var first = new ArchiveWriter(Format.Zip, options))
        {
            first.Add(GetSource("Sample.txt"), "old.txt");
            first.Save(dest);
        }

        using var writer = new ArchiveWriter(Format.Zip, options);
        writer.Add(GetSource("Sample.txt"), "new.txt");
        var full = Path.GetFullPath(dest);
        Io.Configure(new MetadataFailureController(p => Path.GetFullPath(p) == full));
        writer.Save(dest);
        Io.Configure(new());
        return new(dir, dest, null, null, writer.LastTempPath, writer.LastBackupPath);
    }

    /// <summary>Sample.zip を KeepBackupOnUpdate で自己更新して added.txt を足す。.bak への退避後の時刻再設定は失敗させる。</summary>
    private FailureResult UpdateItselfWithAMetadataFailureOnTheBackup(string name)
    {
        var dir  = Get(name);
        var dest = Path.Combine(dir, "self.zip");
        Directory.CreateDirectory(dir);
        File.Copy(GetSource("Sample.zip"), dest);

        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { KeepBackupOnUpdate = true });
        writer.Add(GetSource("Sample.txt"), "added.txt");
        Io.Configure(new MetadataFailureController(p => p.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)));
        writer.Update(dest, dest);
        Io.Configure(new());
        return new(dir, dest, null, null, writer.LastTempPath, writer.LastBackupPath);
    }

    /// <summary>圧縮 Tar を保存する。</summary>
    private void SaveACompressedTar(string dest, CompressionMethod method, bool atomic)
    {
        using var writer = new ArchiveWriter(Format.Tar,
            new CompressionOption { CompressionMethod = method, AtomicSave = atomic });
        writer.Add(GetSource("Sample.txt"), "sample.txt");
        writer.Save(dest);
    }

    /// <summary>
    /// d (ディレクトリ) と f.txt を持つ書庫を作り、それぞれを d2 / f2.txt へ rename して更新する。
    /// 元の書庫と rename 後の書庫のエントリのプロパティを、名前で引ける形で返す。
    /// </summary>
    private (Dictionary<string, EntryProperties> Original, Dictionary<string, EntryProperties> Renamed)
        RenameADirectoryAndAFile(string name, Format format)
    {
        var dir  = Get(name, format.ToString());
        var src  = Path.Combine(dir, "src");
        var sub  = Path.Combine(src, "d");
        var file = Path.Combine(src, "f.txt");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "inner.txt"), "inner");
        File.WriteAllText(file, "file");
        File.SetLastWriteTime(file, new DateTime(2020, 1, 2, 3, 4, 6));
        File.SetAttributes(file, FileAttributes.Hidden | FileAttributes.Archive);
        Directory.SetLastWriteTime(sub, new DateTime(2019, 5, 6, 7, 8, 10));

        var archive = Path.Combine(dir, "source.bin");
        using (var writer = new ArchiveWriter(format))
        {
            writer.Add(sub, "d");
            writer.Add(file, "f.txt");
            writer.Save(archive);
        }

        var map = new Dictionary<int, string>
        {
            [IndexOf(archive, "d")]     = "d2",
            [IndexOf(archive, "f.txt")] = "f2.txt",
        };
        using var source = new MemoryStream(File.ReadAllBytes(archive));
        using var dest = new MemoryStream();
        using (var writer = new ArchiveWriter(format)) writer.Update(source, dest, map);
        var renamedPath = Path.Combine(dir, "renamed.bin");
        File.WriteAllBytes(renamedPath, dest.ToArray());

        return (PropertiesOf(archive), PropertiesOf(renamedPath));
    }

    private static Dictionary<string, EntryProperties> PropertiesOf(string archive)
    {
        using var reader = new ArchiveReader(archive);
        return reader.Items.ToDictionary(e => e.FullName,
            e => new EntryProperties(e.IsDirectory, e.LastWriteTime, e.Attributes));
    }

    /// <summary>
    /// 列挙が拒否されるディレクトリ (denied) と ok.txt を持つフォルダーを SkipInaccessibleFiles=true で Add して保存する。
    /// 通知された FileSkipped と、保存した書庫のパス、拒否したディレクトリのパスを返す。
    /// </summary>
    private (List<FileSkippedEventArgs> Skipped, string Dest, string Denied) SaveWithADeniedDirectory(string name)
    {
        var root   = Get(name, "src");
        var denied = Path.Combine(root, "denied");
        Directory.CreateDirectory(denied);
        File.WriteAllText(Path.Combine(root, "ok.txt"), "ok");
        File.WriteAllText(Path.Combine(denied, "secret.txt"), "secret");
        var dest = Get(name, "out.zip");

        var skipped = new List<FileSkippedEventArgs>();
        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { SkipInaccessibleFiles = true });
        writer.FileSkipped += (_, e) => skipped.Add(e);
        Io.Configure(new DenyEnumerationController(denied));
        writer.Add(root);
        Io.Configure(new());
        writer.Save(dest);
        return (skipped, dest, denied);
    }

    /// <summary>
    /// kept.txt を Add した後に、列挙が拒否されるディレクトリを含むフォルダーを Add して失敗させ、
    /// 投げられた例外と、その後に保存した書庫のパスを返す。
    /// </summary>
    private (Exception Error, string Dest) AddADeniedDirectory(string name)
    {
        var root   = Get(name, "src");
        var denied = Path.Combine(root, "z-denied");
        Directory.CreateDirectory(denied);
        File.WriteAllText(Path.Combine(root, "partial.txt"), "partial");
        Directory.CreateDirectory(Path.Combine(root, "a-sub"));
        File.WriteAllText(Path.Combine(root, "a-sub", "partial2.txt"), "partial2");
        var dest = Get(name, "out.zip");

        using var writer = new ArchiveWriter(Format.Zip);
        writer.Add(GetSource("Sample.txt"), "kept.txt");
        Io.Configure(new DenyEnumerationController(denied));
        var error = Capture(() => writer.Add(root));
        Io.Configure(new());
        writer.Save(dest);
        return (error, dest);
    }

    /// <summary>
    /// Add 後に target を開くと outside.txt へ到達する状態にして、SkipInaccessibleFiles=true で保存する。
    /// ファイルのシンボリックリンク作成には管理者権限が必要なため、IoController.Open で別ファイルのストリームを
    /// 返してリンク追跡を模擬する。投げられた例外・通知された FileSkipped・target のパスを返す。
    /// </summary>
    private (Exception Error, List<FileSkippedEventArgs> Skipped, string Target) SaveWhileTheOpenFollowsALink(string name)
    {
        var dir     = Get(name);
        var target  = Path.Combine(dir, "target.txt");
        var outside = Path.Combine(dir, "outside.txt");
        Directory.CreateDirectory(dir);
        File.WriteAllText(target, "target");
        File.WriteAllText(outside, "outside-secret");

        var skipped = new List<FileSkippedEventArgs>();
        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { SkipInaccessibleFiles = true });
        writer.FileSkipped += (_, e) => skipped.Add(e);
        writer.Add(target, "target.txt");
        Io.Configure(new RedirectOpenController(target, outside));
        var error = Capture(() => writer.Save(Path.Combine(dir, "out.zip")));
        Io.Configure(new());
        return (error, skipped, target);
    }

    /// <summary>
    /// target.txt を Add した後で、ファイルを outside フォルダーへの junction に差し替え、SkipInaccessibleFiles=true で保存する。
    /// 投げられた例外と、通知された FileSkipped を返す。
    /// </summary>
    private (Exception Error, List<FileSkippedEventArgs> Skipped) SaveAfterReplacingTheFileWithAJunction(string name)
    {
        var dir     = Get(name);
        var target  = Path.Combine(dir, "target.txt");
        var outside = Path.Combine(dir, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "secret");
        File.WriteAllText(target, "target");

        var skipped = new List<FileSkippedEventArgs>();
        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { SkipInaccessibleFiles = true });
        writer.FileSkipped += (_, e) => skipped.Add(e);
        writer.Add(target, "target.txt");

        File.Delete(target);
        ReparsePointSafetyTest.CreateJunction(target, outside);
        try { return (Capture(() => writer.Save(Path.Combine(dir, "out.zip"))), skipped); }
        finally { ReparsePointSafetyTest.DeleteJunction(target); }
    }

    /// <summary>例外とその内部例外 (AggregateException を含む) を列挙する。</summary>
    private static IEnumerable<Exception> Flatten(Exception error)
    {
        if (error is null) yield break;
        yield return error;
        if (error is AggregateException agg)
        {
            foreach (var inner in agg.InnerExceptions)
                foreach (var e in Flatten(inner)) yield return e;
        }
        else
        {
            foreach (var e in Flatten(error.InnerException)) yield return e;
        }
    }

    /// <summary>
    /// 1 ファイルごとに値の違う、圧縮で縮む内容 (同じ値の連続) のファイルを作成して、パスを返す。
    /// </summary>
    private static string[] CreateSourceFiles(string dir, int count, int size)
    {
        Directory.CreateDirectory(dir);
        var buffer = new byte[size];
        var files  = new string[count];
        for (var i = 0; i < count; i++)
        {
            Array.Fill(buffer, (byte)(i + 1));
            files[i] = Path.Combine(dir, $"file{i:D2}.bin");
            File.WriteAllBytes(files[i], buffer);
        }
        return files;
    }

    /// <summary>
    /// FileCompressing / FileCompressed を lock 内で発生順に記録する。
    /// イベントは 7-Zip のコールバックスレッドから届き、SetCompleted と並行しうるため、
    /// 記録自体はロックで直列化する (記録順 = 発火順)。
    /// </summary>
    private static List<FileEventRecord> RecordFileEvents(ArchiveWriter writer)
    {
        var events = new List<FileEventRecord>();
        var sync   = new object();
        void Record(bool started, ArchiveFileEventArgs e)
        {
            var record = new FileEventRecord(started, e.Index, e.Target?.FullName,
                Environment.CurrentManagedThreadId);
            lock (sync) events.Add(record);
        }
        writer.FileCompressing += (_, e) => Record(true, e);
        writer.FileCompressed  += (_, e) => Record(false, e);
        return events;
    }

    /// <summary>
    /// ファイルを Add した順に、各ファイルの FileCompressing、FileCompressed の順に並んだ、期待するイベントの列を返す。
    /// </summary>
    private static List<(bool Started, int Index, string Target)> ExpectedFileEvents(string[] files) =>
        [.. files.SelectMany((file, i) => new[] { (true, i, file), (false, i, file) })];

    /// <summary>FileCompressing(k) と FileCompressed(k) が、別のスレッドから届いた組の数を返す。</summary>
    private static int CountThreadSwitches(List<FileEventRecord> events)
    {
        var count = 0;
        for (var i = 0; i + 1 < events.Count; i += 2)
        {
            if (events[i].ThreadId != events[i + 1].ThreadId) count++;
        }
        return count;
    }

    #endregion

    #region 保存先がフォルダー・自分が作っていないパス

    /// <summary>AtomicSave の保存先が既存フォルダーなら、IOException で拒否し、フォルダーは中身ごと残る。</summary>
    [TestCase("save")]
    [TestCase("update")]
    public void AnAtomicSaveOntoADirectory_IsRejectedAndKeepsTheDirectory(string operation)
    {
        var dir    = Get(nameof(AnAtomicSaveOntoADirectory_IsRejectedAndKeepsTheDirectory), operation);
        var source = Path.Combine(dir, "source.zip");
        var dest   = Path.Combine(dir, "dest.zip");
        var keep   = Path.Combine(dest, "keep.txt");
        Directory.CreateDirectory(dest);
        File.WriteAllText(keep, "keep");
        using (var seed = new ArchiveWriter(Format.Zip))
        {
            seed.Add(GetSource("Sample.txt"), "old.txt");
            seed.Save(source);
        }

        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { AtomicSave = true });
        writer.Add(GetSource("Sample.txt"), "new.txt");

        Assert.That(() =>
        {
            if (operation == "save") writer.Save(dest);
            else writer.Update(source, dest);
        }, Throws.TypeOf<IOException>());
        Assert.That(File.Exists(keep), Is.True);
        Assert.That(Directory.GetFileSystemEntries(dir).Select(Path.GetFileName),
            Is.EquivalentTo(new[] { "source.zip", "dest.zip" }));
    }

    /// <summary>末尾に区切り文字がある保存先は IOException で拒否し、中身を残して一時ファイルも作らない。</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void AnAtomicSaveOntoADirectoryWithATrailingSeparator_IsRejected(bool existing)
    {
        var dir  = Get(nameof(AnAtomicSaveOntoADirectoryWithATrailingSeparator_IsRejected), $"{existing}");
        var dest = Path.Combine(dir, "out");
        Directory.CreateDirectory(dir);
        if (existing)
        {
            Directory.CreateDirectory(dest);
            File.WriteAllText(Path.Combine(dest, "keep.txt"), "keep");
        }
        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { AtomicSave = true });
        writer.Add(GetSource("Sample.txt"), "new.txt");

        Assert.That(() => writer.Save(dest + Path.DirectorySeparatorChar), Throws.TypeOf<IOException>());
        Assert.That(Directory.GetFileSystemEntries(dir, "*", SearchOption.AllDirectories)
            .Select(e => Path.GetRelativePath(dir, e)),
            Is.EquivalentTo(existing ? new[] { "out", Path.Combine("out", "keep.txt") } : []));
    }

    /// <summary>ロック中ファイルの一時コピー用フォルダーを削除できなかった場合、LastTempPath がそれを指す。</summary>
    [Test]
    public void AnUndeletedCopyDirectory_IsReportedAsTheLastTempPath()
    {
        var dir  = Get(nameof(AnUndeletedCopyDirectory_IsReportedAsTheLastTempPath));
        var file = CreateSourceFiles(dir, 1, 16)[0];
        var before = Directory.GetDirectories(Path.GetTempPath(), "SevenZip_*");
        FileStream held = null;
        using var writer = new ArchiveWriter(Format.Zip);
        writer.Add(file);
        writer.FileCompressed += (_, _) =>
        {
            var copy = Directory.GetDirectories(Path.GetTempPath(), "SevenZip_*").Except(before)
                .SelectMany(Directory.GetFiles)
                .First(e => e.EndsWith("_file00.bin", StringComparison.Ordinal));
            held = new FileStream(copy, FileMode.Open, FileAccess.Read, FileShare.Read);
        };

        try
        {
            Exception error;
            using (new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            {
                error = Capture(() => writer.Save(Path.Combine(dir, "out.zip")));
            }

            Assert.That(error, Is.Not.Null);
            Assert.That(writer.LastTempPath, Is.EqualTo(Path.GetDirectoryName(held.Name)));
        }
        finally
        {
            if (held is not null)
            {
                held.Dispose();
                Directory.Delete(Path.GetDirectoryName(held.Name), true);
            }
        }
    }

    /// <summary>分割保存で作れなかった既存の .002 (フォルダー・読み取り専用ファイル) は、後始末で消さない。</summary>
    [TestCase("directory")]
    [TestCase("readonly")]
    public void AFailedVolume_KeepsTheExistingPathItCouldNotCreate(string kind)
    {
        var dir    = Get(nameof(AFailedVolume_KeepsTheExistingPathItCouldNotCreate), kind);
        var source = Path.Combine(dir, "source.bin");
        var dest   = Path.Combine(dir, "out.7z");
        var second = $"{dest}.002";
        Directory.CreateDirectory(dir);
        var content = new byte[4096];
        new Random(1).NextBytes(content);
        File.WriteAllBytes(source, content);
        if (kind == "directory")
        {
            Directory.CreateDirectory(second);
            File.WriteAllText(Path.Combine(second, "keep.txt"), "keep");
        }
        else
        {
            File.WriteAllText(second, "keep");
            File.SetAttributes(second, FileAttributes.ReadOnly);
        }

        try
        {
            using var writer = new ArchiveWriter(Format.SevenZip, new CompressionOption { VolumeSize = 1024 });
            writer.Add(source, "source.bin");

            Assert.That(() => writer.Save(dest), Throws.Exception);
            Assert.That(File.Exists(kind == "directory" ? Path.Combine(second, "keep.txt") : second), Is.True);
            Assert.That(File.Exists($"{dest}.001"), Is.False);
        }
        finally
        {
            if (kind == "readonly" && File.Exists(second)) File.SetAttributes(second, FileAttributes.Normal);
        }
    }

    /// <summary>TAR の一時フォルダーを削除できなかった場合、LastTempPath がそのフォルダーを指す。</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void AnUndeletedTarDirectory_IsReportedAsTheLastTempPath(bool atomic)
    {
        var dir  = Get(nameof(AnUndeletedTarDirectory_IsReportedAsTheLastTempPath), $"{atomic}");
        var dest = Path.Combine(dir, "out.tar");
        Directory.CreateDirectory(dir);
        using var writer = new ArchiveWriter(Format.Tar, new CompressionOption { AtomicSave = atomic });
        writer.Add(GetSource("Sample.txt"), "sample.txt");
        Io.Configure(new TarDirectoryDeleteFailureController());

        var error = Capture(() => writer.Save(dest));
        Io.Configure(new());

        Assert.That(error, Is.Not.Null);
        Assert.That(writer.LastTempPath, Does.Match(@"[\\/][0-9a-f]{32}$"));
        Assert.That(Directory.Exists(writer.LastTempPath), Is.True);
    }

    #endregion

    #region 長い名前

    /// <summary>Add(Stream) の名前が長くても一時ファイルを作れて、エントリ名は元のままになる。</summary>
    [Test]
    public void AStreamWithAVeryLongName_IsStoredUnderTheSameName()
    {
        var dir  = Get(nameof(AStreamWithAVeryLongName_IsStoredUnderTheSameName));
        var dest = Path.Combine(dir, "out.zip");
        var name = new string('a', 240) + ".txt";
        using (var writer = new ArchiveWriter(Format.Zip))
        {
            writer.Add(new MemoryStream([1, 2, 3]), name);
            writer.Save(dest);
        }

        Assert.That(NamesOf(dest), Is.EqualTo(new[] { name }));
    }

    #endregion

    #region 進捗とイベント

    /// <summary>圧縮開始以降の Count は処理済み数で、減らずに TotalCount へ届く。</summary>
    [TestCase(Format.SevenZip, 1)]
    [TestCase(Format.SevenZip, 4)]
    [TestCase(Format.Zip, 1)]
    [TestCase(Format.Zip, 4)]
    public void TheProgressCount_CountsCompletedItems(Format format, int threads)
    {
        var dir   = Get(nameof(TheProgressCount_CountsCompletedItems), $"{format}{threads}");
        var files = CreateSourceFiles(dir, 4, 256 * 1024);
        var empty = Path.Combine(dir, "empty.bin");
        var child = Path.Combine(dir, "child");
        var first = Path.Combine(dir, $"first.{format}");
        File.WriteAllBytes(empty, []);
        Directory.CreateDirectory(child);

        var saved = new ReportList();
        using (var writer = new ArchiveWriter(format, new CompressionOption { ThreadCount = threads }))
        {
            writer.Add(child);
            writer.Add(empty);
            foreach (var file in files) writer.Add(file);
            writer.Save(first, saved);
        }

        var updated = new ReportList();
        using (var writer = new ArchiveWriter(format, new CompressionOption { ThreadCount = threads }))
        {
            writer.Add(files[0], "added.bin");
            writer.Update(first, Path.Combine(dir, $"second.{format}"), updated);
        }

        foreach (var reports in new[] { saved, updated })
        {
            var compressing = reports.Items.SkipWhile(e => e.State != ProgressState.Start).ToList();
            var counts      = compressing.Select(e => e.Count).ToList();
            var total       = compressing[0].TotalCount;

            Assert.That(counts[0], Is.LessThan(total));
            Assert.That(counts, Is.Ordered);
            Assert.That(counts[^1], Is.EqualTo(total));
        }
    }

    /// <summary>ファイルを開けず保存が失敗しても、FileCompressing と FileCompressed は組になる。</summary>
    [Test]
    public void AFileThatCannotBeOpened_StillFiresFileCompressedOnce()
    {
        var dir  = Get(nameof(AFileThatCannotBeOpened_StillFiresFileCompressedOnce));
        var file = CreateSourceFiles(dir, 1, 16)[0];
        using var writer = new ArchiveWriter(Format.Zip);
        writer.Add(file);
        var events = RecordFileEvents(writer);
        Exception error;
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            error = Capture(() => writer.Save(Path.Combine(dir, "out.zip")));
        }

        Assert.That(Flatten(error).Any(e => e is IOException), Is.True);
        Assert.That(events.Select(e => (e.Started, e.Index)), Is.EqualTo(new[] { (true, 0), (false, 0) }));
    }

    /// <summary>圧縮途中の読み取りに失敗しても FileCompressed は 1 回出て、終了ハンドラーの例外は元の失敗を隠さない。</summary>
    [TestCase(Format.Zip, false)]
    [TestCase(Format.Zip, true)]
    [TestCase(Format.SevenZip, false)]
    [TestCase(Format.SevenZip, true)]
    public void AReadFailureWhileCompressing_StillFiresFileCompressedOnce(Format format, bool handlerThrows)
    {
        var dir  = Get(nameof(AReadFailureWhileCompressing_StillFiresFileCompressedOnce), $"{format}{handlerThrows}");
        var file = CreateSourceFiles(dir, 1, 4096)[0];
        using var writer = new ArchiveWriter(format);
        writer.Add(file);
        var events = RecordFileEvents(writer);
        if (handlerThrows) writer.FileCompressed += (_, _) => throw new InvalidOperationException("handler");
        Io.Configure(new ReadFailureController());

        var error = Capture(() => writer.Save(Path.Combine(dir, "out.bin")));
        Io.Configure(new());

        Assert.That(Flatten(error).Select(e => e.Message), Has.Member("read failed"));
        Assert.That(events.Select(e => (e.Started, e.Index)), Is.EqualTo(new[] { (true, 0), (false, 0) }));
    }

    /// <summary>失敗の報告で Cancel が解除されても、FileCompressed は 1 回だけになる。</summary>
    [TestCase(Format.Zip)]
    [TestCase(Format.SevenZip)]
    public void AnIgnoredOpenFailure_FiresFileCompressedOnce(Format format)
    {
        var dir  = Get(nameof(AnIgnoredOpenFailure_FiresFileCompressedOnce), $"{format}");
        var file = CreateSourceFiles(dir, 1, 16)[0];
        using var writer = new ArchiveWriter(format);
        writer.Add(file);
        var events = RecordFileEvents(writer);
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Attempt(() => writer.Save(Path.Combine(dir, "out.bin"), new IgnoreFailures()));
        }

        Assert.That(events.Select(e => (e.Started, e.Index)), Is.EqualTo(new[] { (true, 0), (false, 0) }));
    }

    #endregion

    #region 更新元の解読

    /// <summary>ZIP の Update は、指定した Encoding で既存エントリ名を解読して削除する。</summary>
    [Test]
    public void UpdatingAZip_DecodesTheExistingNamesWithTheGivenEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var cyrillic = Encoding.GetEncoding(1251);
        var dir      = Get(nameof(UpdatingAZip_DecodesTheExistingNamesWithTheGivenEncoding));
        var source   = Path.Combine(dir, "source.zip");
        var dest     = Path.Combine(dir, "dest.zip");
        Directory.CreateDirectory(dir);
        using (var zip = new ZipArchive(File.Create(source), ZipArchiveMode.Create, false, cyrillic))
        {
            foreach (var name in new[] { "привет.txt", "keep.txt" })
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write([1, 2, 3]);
            }
        }

        using (var writer = new ArchiveWriter(Format.Zip, new CompressionOption { Encoding = cyrillic }))
        {
            writer.Remove("привет.txt");
            writer.Update(source, dest);
        }

        Assert.That(NamesOf(dest), Is.EqualTo(new[] { "keep.txt" }));
    }

    /// <summary>暗号化ソリッド 7z は、sourcePassword だけを指定して削除できる。</summary>
    [Test]
    public void RemovingFromAnEncryptedSolidArchive_WorksWithOnlyTheSourcePassword()
    {
        var dir    = Get(nameof(RemovingFromAnEncryptedSolidArchive_WorksWithOnlyTheSourcePassword));
        var files  = CreateSourceFiles(dir, 3, 4096);
        var source = Path.Combine(dir, "source.7z");
        var dest   = Path.Combine(dir, "dest.7z");
        using (var seed = new ArchiveWriter(Format.SevenZip, new CompressionOption { Password = "password" }))
        {
            foreach (var file in files) seed.Add(file);
            seed.Save(source);
        }

        using (var writer = new ArchiveWriter(Format.SevenZip))
        {
            writer.Remove("file01.bin");
            writer.Update(source, dest, "password", null);
        }

        using var reader = new ArchiveReader(dest, "password");
        Assert.That(reader.Items.Select(e => e.FullName), Is.EquivalentTo(new[] { "file00.bin", "file02.bin" }));
        var extracted = Path.Combine(dir, "extracted");
        reader.Save(extracted);
        Assert.That(File.ReadAllBytes(Path.Combine(extracted, "file02.bin")), Is.EqualTo(File.ReadAllBytes(files[2])));
    }

    /// <summary>暗号化ソリッド 7z の組み直しで別の出力パスワードを指定すると失敗し、原本は変わらない。</summary>
    [Test]
    public void RemovingFromAnEncryptedSolidArchive_WithAnotherPassword_FailsAndKeepsTheSource()
    {
        var dir    = Get(nameof(RemovingFromAnEncryptedSolidArchive_WithAnotherPassword_FailsAndKeepsTheSource));
        var files  = CreateSourceFiles(dir, 3, 4096);
        var source = Path.Combine(dir, "source.7z");
        using (var seed = new ArchiveWriter(Format.SevenZip, new CompressionOption { Password = "password" }))
        {
            foreach (var file in files) seed.Add(file);
            seed.Save(source);
        }
        var original = File.ReadAllBytes(source);

        using var writer = new ArchiveWriter(Format.SevenZip, new CompressionOption { Password = "another" });
        writer.Remove("file01.bin");

        Assert.That(() => writer.Update(source, source, "password", null), Throws.Exception);
        Assert.That(File.ReadAllBytes(source), Is.EqualTo(original));
    }

    #endregion

    #region Controllers

    /// <summary>GUID 名のフォルダー (TAR の一時フォルダー) の削除を失敗させる IoController。</summary>
    private sealed class TarDirectoryDeleteFailureController : IoController
    {
        public override void Delete(string path)
        {
            if (Directory.Exists(path) && Regex.IsMatch(Path.GetFileName(path), "^[0-9a-f]{32}$"))
                throw new IOException("delete failed");
            base.Delete(path);
        }
    }

    /// <summary>開いたファイルの読み取りを IOException にする IoController。</summary>
    private sealed class ReadFailureController : IoController
    {
        public override FileStream Open(string path) => new ReadFailureStream(path);
    }

    private sealed class ReadFailureStream(string path) :
        FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
    {
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("read failed");

        public override int Read(Span<byte> buffer) => throw new IOException("read failed");
    }

    /// <summary>失敗の Report の Cancel を解除する IProgress 実装。</summary>
    private sealed class IgnoreFailures : IProgress<Report>
    {
        public void Report(Report value)
        {
            if (value.State == ProgressState.Failed) value.Cancel = false;
        }
    }

    /// <summary>受け取った Report を順に保持する IProgress 実装。</summary>
    private sealed class ReportList : IProgress<Report>
    {
        public List<Report> Items { get; } = [];

        public void Report(Report value)
        {
            lock (Items) Items.Add(value);
        }
    }

    /// <summary>
    /// 指定ディレクトリのファイル列挙を、実際の遅延列挙と同じく MoveNext の時点で
    /// UnauthorizedAccessException にする IoController。
    /// </summary>
    private sealed class DenyEnumerationController(string denied) : IoController
    {
        public override IEnumerable<string> GetFiles(string path, string pattern, SearchOption option) =>
            IsDenied(path) ? Deny(path) : base.GetFiles(path, pattern, option);

        private bool IsDenied(string path) =>
            string.Equals(Path.GetFullPath(path), Path.GetFullPath(denied), StringComparison.OrdinalIgnoreCase);

        private static IEnumerable<string> Deny(string path)
        {
            if (path.Length >= 0) throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
            yield break;
        }
    }

    /// <summary>
    /// 書庫の保存で生成した tmp (GUID.zip / GUID.zip.tmp) から dest への移動を失敗させる IoController。
    /// restoreFails なら、退避した GUID.bak から dest への復元も失敗させる。
    /// deleteFails なら、tmp の削除を失敗させる。失敗は IOException の "move failed" / "restore failed" / "delete failed"。
    /// </summary>
    private sealed class MoveFailureController(string dest, bool restoreFails, bool deleteFails) : IoController
    {
        public override void Move(string src, string target)
        {
            if (IsDest(target) && IsTemp(src)) throw new IOException("move failed");
            if (restoreFails && IsDest(target) && IsBackup(src)) throw new IOException("restore failed");
            base.Move(src, target);
        }

        public override void Delete(string path)
        {
            if (deleteFails && IsTemp(path)) throw new IOException("delete failed");
            base.Delete(path);
        }

        private bool IsDest(string path) =>
            string.Equals(Path.GetFullPath(path), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase);

        private static bool IsTemp(string path) =>
            Regex.IsMatch(Path.GetFileName(path), @"^[0-9a-f]{32}\.zip(\.tmp)?$");

        private static bool IsBackup(string path) =>
            Regex.IsMatch(Path.GetFileName(path), @"^[0-9a-f]{32}\.bak$");
    }

    /// <summary>条件に合うパスへの作成日時の再設定を IOException にする IoController。</summary>
    private sealed class MetadataFailureController(Func<string, bool> predicate) : IoController
    {
        public override void SetCreationTime(string path, DateTime time)
        {
            if (predicate(path)) throw new IOException("metadata failed");
            base.SetCreationTime(path, time);
        }
    }

    /// <summary>指定パスのオープンを別ファイルへ差し向ける IoController (リンク追跡の模擬)。</summary>
    private sealed class RedirectOpenController(string from, string to) : IoController
    {
        public override FileStream Open(string path) =>
            string.Equals(Path.GetFullPath(path), Path.GetFullPath(from), StringComparison.OrdinalIgnoreCase)
                ? base.Open(to)
                : base.Open(path);
    }

    #endregion
}
