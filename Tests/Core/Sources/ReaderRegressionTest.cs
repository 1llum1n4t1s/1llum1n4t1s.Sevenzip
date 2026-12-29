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
using System.Runtime.InteropServices;
using System.Text;
namespace Cube.FileSystem.SevenZip.Tests;

///
/// ReaderRegressionTest
///
/// <summary>
/// 読み取り (ArchiveReader / ExtractCallback / OpenCallback / SafePath) 経路の
/// レビュー指摘に対する回帰テスト。
/// </summary>
///
/// <remarks>
/// 範囲外 index のテストは「native へ渡る前に managed 側で拒否される」ことだけを
/// 検証する。修正前の実装では 7z.dll が無検査で配列参照してプロセスごと落ちうるため、
/// 範囲外 index を native へ届かせる形のテストは書かない。
/// </remarks>
///
[TestFixture]
internal class ReaderRegressionTest : FileFixture
{
    #region Open (R7 / R9)

    ///
    /// OpenHeaderEncrypted_CancelPassword_ThrowsOperationCanceled
    ///
    /// <summary>
    /// ヘッダー暗号化書庫のパスワード要求を利用者がキャンセルした場合、
    /// UnknownError (COMException) ではなく OperationCanceledException になること。
    /// </summary>
    ///
    [Test]
    public void OpenHeaderEncrypted_CancelPassword_ThrowsOperationCanceled()
    {
        var src   = GetSource("PasswordHeader.7z");
        var query = new Query<string>(e => e.Cancel = true);

        Assert.That(() => { using var r = new ArchiveReader(src, query); },
            Throws.InstanceOf<OperationCanceledException>());
    }

    /// <summary>Stream 版コンストラクタに null を渡すと、形式判定の NullReferenceException ではなく ArgumentNullException になる。</summary>
    [Test]
    public void ANullStream_IsRejected()
    {
        var error = Assert.Throws<ArgumentNullException>(() => { using var r = new ArchiveReader((Stream)null, leaveOpen: false); });

        Assert.That(error.ParamName, Is.EqualTo("src"));
    }

    /// <summary>パスワードとオプション付きの Stream 版コンストラクタでも、null は ArgumentNullException になる。</summary>
    [Test]
    public void ANullStreamWithAPasswordAndOptions_IsRejected()
    {
        var error = Assert.Throws<ArgumentNullException>(() => { using var r = new ArchiveReader((Stream)null, "", new ArchiveOption()); });

        Assert.That(error.ParamName, Is.EqualTo("src"));
    }

    /// <summary>シーク不可 Stream の形式判定が失敗したとき、所有権を受け取った Stream は閉じられる。</summary>
    [Test]
    public void ANonSeekableStreamTheReaderOwns_IsClosedWhenOpeningFails()
    {
        using var src = new NonSeekableStream(File.ReadAllBytes(GetSource("Sample.zip")));
        Assert.Throws<NotSupportedException>(() => { using var r = new ArchiveReader(src, leaveOpen: false); });

        Assert.That(src.IsDisposed, Is.True);
    }

    /// <summary>シーク不可 Stream の形式判定が失敗しても、呼び出し側が所有する (leaveOpen=true) Stream は閉じない。</summary>
    [Test]
    public void ANonSeekableStreamTheCallerOwns_StaysOpenWhenOpeningFails()
    {
        using var src = new NonSeekableStream(File.ReadAllBytes(GetSource("Sample.zip")));
        Assert.Throws<NotSupportedException>(() => { using var r = new ArchiveReader(src); });

        Assert.That(src.IsDisposed, Is.False);
    }

    #endregion

    #region Index validation (R1)

    /// <summary>Save(dest, uint[], …) に Items.Count 以上の index を含めると、7z.dll へ渡す前に ArgumentOutOfRangeException になる。</summary>
    [Test]
    public void AnIndexEqualToTheItemCount_IsRejectedBySave()
    {
        var dest = Get(nameof(AnIndexEqualToTheItemCount_IsRejectedBySave));
        using var reader = new ArchiveReader(GetSource("Sample.zip"));
        var count = (uint)reader.Items.Count;

        Assert.That(() => reader.Save(dest, [0, count], null), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    /// <summary>uint.MaxValue の index は、7z.dll へ渡す前に ArgumentOutOfRangeException になる。</summary>
    [Test]
    public void TheMaximumIndex_IsRejectedBySave()
    {
        var dest = Get(nameof(TheMaximumIndex_IsRejectedBySave));
        using var reader = new ArchiveReader(GetSource("Sample.zip"));

        Assert.That(() => reader.Save(dest, [uint.MaxValue], null), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    /// <summary>範囲外の index を拒否した後も、reader は壊れず、正常な index を展開できる。</summary>
    [Test]
    public void AfterARejectedIndex_TheReaderStillExtractsAValidIndex()
    {
        var dest = Get(nameof(AfterARejectedIndex_TheReaderStillExtractsAValidIndex));
        using var reader = new ArchiveReader(GetSource("Sample.zip"));
        try { reader.Save(dest, [(uint)reader.Items.Count], null); }
        catch (ArgumentOutOfRangeException) { }

        reader.Save(dest, [0], null);

        Assert.That(Directory.GetFileSystemEntries(dest, "*", SearchOption.AllDirectories)
            .Select(e => Path.GetRelativePath(dest, e)), Is.EqualTo(new[] { "Sample" }));
    }

    /// <summary>Extract(dict) の負のキーは、uint キャストで巨大値へ化ける前に ArgumentOutOfRangeException になる。</summary>
    [Test]
    public void ANegativeKey_IsRejectedByExtract()
    {
        using var reader = new ArchiveReader(GetSource("Sample.zip"));
        using var output = new MemoryStream();

        Assert.That(() => reader.Extract(-1, output), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(output.Length, Is.Zero);
    }

    /// <summary>Extract(dict) の Items.Count 以上のキーは、ArgumentOutOfRangeException になる。</summary>
    [Test]
    public void AKeyEqualToTheItemCount_IsRejectedByExtract()
    {
        using var reader = new ArchiveReader(GetSource("Sample.zip"));
        using var output = new MemoryStream();

        Assert.That(() => reader.Extract(reader.Items.Count, output), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(output.Length, Is.Zero);
    }

    /// <summary>別の reader のエントリ (index が自分の Items.Count 以上) は、拡張メソッド Save(dest, item) が native へ届く前に拒否する。</summary>
    [Test]
    public void AnEntityFromAnotherReader_IsRejectedBySave()
    {
        var dest = Get(nameof(AnEntityFromAnotherReader_IsRejectedBySave));
        using var large = new ArchiveReader(GetSource("Sample.zip"));
        using var small = new ArchiveReader(GetSource("Sample.txt.gz"));
        var foreign = large.Items.Last();

        Assert.That(() => small.Save(dest, foreign), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    #endregion

    #region Stream errors (R5)

    /// <summary>展開中に入力書庫 Stream の読み取りが失敗すると、元の IOException が SevenZipException の内側に保持される。</summary>
    [Test]
    public void AReadFailure_KeepsTheOriginalIOException()
    {
        using var src = new FailingReadStream(CreateStoredSevenZip());
        using var reader = new ArchiveReader(src);
        var expected = new IOException("injected read failure");
        src.Failure = expected;

        var error = Assert.Throws<SevenZipException>(() => reader.Save(Get(nameof(AReadFailure_KeepsTheOriginalIOException))));

        Assert.That(Chain(error), Does.Contain(expected));
    }

    /// <summary>失敗した操作の後の操作でも、新しい読み取り失敗の IOException が通知される (通知済みフラグは操作ごとにリセットされる)。</summary>
    [Test]
    public void AReadFailureAfterAPreviousFailure_KeepsTheNewIOException()
    {
        using var src = new FailingReadStream(CreateStoredSevenZip());
        using var reader = new ArchiveReader(src);
        src.Failure = new IOException("injected read failure #0");
        Assert.Throws<SevenZipException>(() => reader.Save(Get(nameof(AReadFailureAfterAPreviousFailure_KeepsTheNewIOException), "0")));
        var expected = new IOException("injected read failure #1");
        src.Failure = expected;

        var error = Assert.Throws<SevenZipException>(() =>
            reader.Save(Get(nameof(AReadFailureAfterAPreviousFailure_KeepsTheNewIOException), "1")));

        Assert.That(Chain(error), Does.Contain(expected));
    }

    #endregion

    #region Path sanitization (R2 / R3)

    /// <summary>
    /// 予約デバイス名は、拡張子の有無にかかわらず先頭に "_" を付けて無害化される。
    /// 上付き数字の COM¹ / LPT³ も、Microsoft の命名規則どおり予約名として扱う。
    /// </summary>
    [TestCase("CON", ExpectedResult = "_CON")]
    [TestCase("com1.txt", ExpectedResult = "_com1.txt")]
    [TestCase("COM¹", ExpectedResult = "_COM¹")]
    [TestCase("lpt³.txt", ExpectedResult = "_lpt³.txt")]
    [TestCase("COM²\\a", ExpectedResult = "_COM²\\a")]
    [TestCase("COM4x", ExpectedResult = "COM4x")]
    public string SafePath_ReservedDeviceNames_AreEscaped(string src) => new SafePath(src)
    {
        AllowParentDirectory  = false,
        AllowDriveLetter      = false,
        AllowCurrentDirectory = false,
        AllowInactivation     = false,
        AllowUnc              = false,
    }.Value;

    ///
    /// SafePath_SegmentsEmptyAfterEscape_AreRemoved
    ///
    /// <summary>
    /// 末尾の空白・ピリオド除去で空になるセグメントが空要素として残らず、
    /// 結合結果がルート付き / UNC 形式のパスにならないこと。
    /// </summary>
    ///
    [TestCase(@"...\a", ExpectedResult = "a")]
    [TestCase(@"   \x\y", ExpectedResult = @"x\y")]
    [TestCase(@". .\b", ExpectedResult = "b")]
    [TestCase(@"...\...", ExpectedResult = "")]
    [TestCase(@"a\ . \b", ExpectedResult = @"a\b")]
    [TestCase(@"...\\x\y", ExpectedResult = @"x\y")]
    public string SafePath_SegmentsEmptyAfterEscape_AreRemoved(string src) => new SafePath(src)
    {
        AllowParentDirectory  = false,
        AllowDriveLetter      = false,
        AllowCurrentDirectory = false,
        AllowInactivation     = false,
        AllowUnc              = false,
    }.Value;

    ///
    /// Extract_DotOnlySegment_ExtractsInsideDestination
    ///
    /// <summary>
    /// "..." のようにサニタイズで空になるディレクトリ名を含むエントリが、
    /// ルート付き FullName で Save 全体を中断させず、展開先配下へ書き出されること。
    /// </summary>
    ///
    [Test]
    public void Extract_DotOnlySegment_ExtractsInsideDestination()
    {
        var zip  = Get(nameof(Extract_DotOnlySegment_ExtractsInsideDestination), "src.zip");
        var dest = Get(nameof(Extract_DotOnlySegment_ExtractsInsideDestination), "dest");
        Io.CreateDirectory(Io.GetDirectoryName(zip));
        using (var fs = File.Create(zip))
        using (var za = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            using var w = za.CreateEntry(".../a.txt").Open();
            w.Write("hello"u8);
        }

        using var reader = new ArchiveReader(zip);
        Assert.That(reader.Items.Select(e => e.FullName), Is.EqualTo(new[] { "a.txt" }));
        reader.Save(dest);
        Assert.That(File.ReadAllText(Path.Combine(dest, "a.txt")), Is.EqualTo("hello"));
    }

    ///
    /// Writer_DotOnlySegment_IsNotStoredAsRootedName
    ///
    /// <summary>
    /// 書き込み側の名前サニタイズも同じ SafePath を使うため、"...\x.txt" を
    /// 追加名に指定しても書庫へ "\x.txt" (ルート付き) として格納されないこと。
    /// </summary>
    ///
    [Test]
    public void Writer_DotOnlySegment_IsNotStoredAsRootedName()
    {
        using var archive = new MemoryStream();
        using (var writer = new ArchiveWriter(Format.Zip))
        {
            using var input = new MemoryStream("data"u8.ToArray());
            writer.Add(input, @"...\x.txt");
            writer.Save(archive);
        }

        archive.Position = 0;
        using var reader = new ArchiveReader(archive);
        Assert.That(reader.Items.Select(e => e.RawName), Is.EqualTo(new[] { "x.txt" }));
    }

    /// <summary>sourceHint なしの Stream で開いた、FNAME を持たない gzip のエントリには、既定名 "[No name]" が付く。</summary>
    [Test]
    public void ANamelessGZip_IsListedUnderTheDefaultName()
    {
        using var src = NamelessGZip(out _);

        using var reader = new ArchiveReader(src);

        Assert.That(reader.Items.Select(e => e.FullName), Is.EqualTo(new[] { "[No name]" }));
    }

    /// <summary>FNAME を持たない gzip を Save すると、何も書かずに成功するのではなく、既定名のファイルが 1 つ出力される。</summary>
    [Test]
    public void ANamelessGZip_IsSavedUnderTheDefaultName()
    {
        var dest = Get(nameof(ANamelessGZip_IsSavedUnderTheDefaultName));
        using var src = NamelessGZip(out var payload);
        using var reader = new ArchiveReader(src);

        reader.Save(dest);

        Assert.That(Directory.GetFiles(dest, "*", SearchOption.AllDirectories)
            .ToDictionary(e => Path.GetRelativePath(dest, e), File.ReadAllBytes),
            Is.EqualTo(new Dictionary<string, byte[]> { ["[No name]"] = payload }));
    }

    #endregion

    #region Final path verification (R4)

    ///
    /// Extract_DestinationUnderJunctionedAncestor_Succeeds
    ///
    /// <summary>
    /// 展開先 root より上位に junction があっても、出力ハンドルの実体パス検証が
    /// 誤検知せずに展開できること (root と出力の双方を同じ方法で実体解決している)。
    /// </summary>
    ///
    /// <remarks>
    /// 「作成直後の空の親を junction 化する」競合そのものは、テストから時機を
    /// 制御できないため自動テストでは再現していない。検出ロジックは
    /// <see cref="AHandleReachedThroughAJunction_IsRejected"/> で直接検証する。
    /// </remarks>
    ///
    [Test]
    public void Extract_DestinationUnderJunctionedAncestor_Succeeds()
    {
        var root = Get(nameof(Extract_DestinationUnderJunctionedAncestor_Succeeds));
        var real = Path.Combine(root, "real");
        var link = Path.Combine(root, "link");
        Directory.CreateDirectory(real);
        ReparsePointSafetyTest.CreateJunction(link, real);

        try
        {
            var dest = Path.Combine(link, "dest");
            using var reader = new ArchiveReader(GetSource("Sample.zip"));
            reader.Save(dest);
            Assert.That(new FileInfo(Path.Combine(real, "dest", "Sample", "Bar.txt")).Length, Is.EqualTo(7816));
        }
        finally { ReparsePointSafetyTest.DeleteJunction(link); }
    }

    /// <summary>root 配下のハンドルは、許可される。</summary>
    [Test]
    public void AHandleInsideTheRoot_IsAllowed()
    {
        var (root, inside, _) = RootLayout(nameof(AHandleInsideTheRoot_IsAllowed));
        using var rootHandle = FileSystemHelper.OpenDirectory(root);
        using var handle = File.OpenHandle(inside);

        Assert.That(() => FileSystemHelper.ThrowIfOutsideRoot(rootHandle, handle, inside), Throws.Nothing);
    }

    /// <summary>名前の前方一致 ("dest" と "dest2") だけの別ディレクトリのハンドルは、配下と誤認せず拒否する。</summary>
    [Test]
    public void AHandleInASiblingWithTheSamePrefix_IsRejected()
    {
        var (root, _, outside) = RootLayout(nameof(AHandleInASiblingWithTheSamePrefix_IsRejected));
        using var rootHandle = FileSystemHelper.OpenDirectory(root);
        using var handle = File.OpenHandle(outside);

        Assert.That(() => FileSystemHelper.ThrowIfOutsideRoot(rootHandle, handle, outside), Throws.TypeOf<IOException>());
    }

    /// <summary>
    /// パス表記上は root 配下でも、実体が root 外を指す (親が junction に差し替えられた) ハンドルは拒否する。
    /// </summary>
    [Test]
    public void AHandleReachedThroughAJunction_IsRejected()
    {
        var (root, _, outside) = RootLayout(nameof(AHandleReachedThroughAJunction_IsRejected));
        using var rootHandle = FileSystemHelper.OpenDirectory(root);
        var link = Path.Combine(root, "swapped");
        ReparsePointSafetyTest.CreateJunction(link, Path.GetDirectoryName(outside));

        try
        {
            var viaLink = Path.Combine(link, "out.txt");
            using var handle = File.OpenHandle(viaLink);

            Assert.That(() => FileSystemHelper.ThrowIfOutsideRoot(rootHandle, handle, viaLink), Throws.TypeOf<IOException>());
        }
        finally { ReparsePointSafetyTest.DeleteJunction(link); }
    }

    #endregion

    #region Volumes (R6)

    ///
    /// Open_RelativeVolumePath_ResolvesNextVolumes
    ///
    /// <summary>
    /// 相対パス "sub\x.rar.001" で分割書庫を開いたとき、次ボリュームが
    /// "sub\sub\..." へ二重解決されず、全ボリュームを読めること。
    /// </summary>
    ///
    /// <remarks>
    /// カレントディレクトリはプロセス全体の状態なので、finally で必ず戻す
    /// (本テストプロジェクトは並列実行しない)。
    /// </remarks>
    ///
    [Test]
    public void Open_RelativeVolumePath_ResolvesNextVolumes()
    {
        var root = Get(nameof(Open_RelativeVolumePath_ResolvesNextVolumes));
        var sub  = Path.Combine(root, "sub");
        var dest = Path.Combine(root, "dest");
        Directory.CreateDirectory(sub);
        for (var i = 1; i <= 5; i++)
        {
            var name = $"SampleVolume.rar.{i:D3}";
            File.Copy(GetSource(name), Path.Combine(sub, name), true);
        }

        var cwd = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = root;
            using var reader = new ArchiveReader(@"sub\SampleVolume.rar.001");
            reader.Save(dest);
        }
        finally { Environment.CurrentDirectory = cwd; }

        Assert.That(new FileInfo(Path.Combine(dest, "Split", "Manual.pdf")).Length, Is.EqualTo(990040));
    }

    #endregion

    #region Password (R8)

    /// <summary>
    /// 破損したソリッド 7z で後ろのエントリを選んでも、開始と終了のイベントが対になり、
    /// 終了イベントの例外や中断要求が破損の例外を置き換えない。
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void ADamagedSolidArchive_FiresPairedEventsAndKeepsTheDataError(bool throws)
    {
        var dir = Get(nameof(ADamagedSolidArchive_FiresPairedEventsAndKeepsTheDataError), $"{throws}");
        var src = System.IO.Path.Combine(dir, "src.7z");
        System.IO.Directory.CreateDirectory(dir);
        using (var writer = new ArchiveWriter(Format.SevenZip))
        {
            for (var i = 0; i < 4; ++i)
            {
                var data = new byte[4096];
                new Random(i).NextBytes(data);
                using var input = new System.IO.MemoryStream(data);
                writer.Add(input, $"{i}.bin");
            }
            writer.Save(src);
        }
        var bytes = System.IO.File.ReadAllBytes(src);
        for (var i = 40; i < 60; ++i) bytes[i] ^= 0xFF;
        System.IO.File.WriteAllBytes(src, bytes);

        int started = 0, finished = 0;
        using var reader = new ArchiveReader(src);
        reader.FileExtracting += (_, _) => started++;
        reader.FileExtracted  += (_, e) =>
        {
            finished++;
            if (throws) throw new System.IO.FileNotFoundException();
            e.Cancel = true;
        };

        var error = Assert.Throws<SevenZipException>(() =>
            reader.Save(System.IO.Path.Combine(dir, "out"), [1u, 3u], null));

        Assert.That((started > 0, finished), Is.EqualTo((true, started)));
        Assert.That((error.InnerException as SevenZipException)?.Code, Is.EqualTo(SevenZipCode.DataError));
    }

    /// <summary>
    /// 誤パスワードの展開でも開始と終了のイベントが対になり、終了時に出力ファイルを開ける。
    /// </summary>
    [TestCase(Format.Zip, "wrong")]
    [TestCase(Format.SevenZip, "wrong")]
    [TestCase(Format.Zip, "")]
    public void AWrongPassword_FiresPairedEventsAndKeepsTheEncryptionException(Format format, string password)
    {
        var dir  = Get(nameof(AWrongPassword_FiresPairedEventsAndKeepsTheEncryptionException), $"{format}_{password}");
        var src  = System.IO.Path.Combine(dir, "src.bin");
        var dest = System.IO.Path.Combine(dir, "out");
        System.IO.Directory.CreateDirectory(dir);
        using (var writer = new ArchiveWriter(format, new CompressionOption { Password = "right" }))
        {
            writer.Add(GetSource("Sample.txt"));
            writer.Save(src);
        }
        int started = 0, finished = 0;
        using var reader = new ArchiveReader(src, password);
        reader.FileExtracting += (_, _) => started++;
        reader.FileExtracted  += (_, e) =>
        {
            finished++;
            var path = System.IO.Path.Combine(dest, e.Target.FullName);
            if (System.IO.File.Exists(path)) System.IO.File.OpenRead(path).Dispose();
        };

        Assert.That(() => reader.Save(dest), Throws.TypeOf<EncryptionException>());
        Assert.That((started, finished), Is.EqualTo((1, 1)));
    }

    /// <summary>
    /// パスワード要求後の、暗号化エントリの DataError は、WrongPassword として扱う。
    /// </summary>
    /// <remarks>
    /// 暗号化・非暗号化混在で破損を含む書庫を作るのは難しいため、ExtractCallback を
    /// 直接駆動して 7z.dll の呼び出し順 (CryptoGetTextPassword → GetStream →
    /// PrepareOperation → SetOperationResult) を再現する。
    /// 暗号化されていないエントリの DataError が WrongPassword にならないことは、
    /// <see cref="ExtractCallbackTest"/> の ADataErrorOnAPlainEntry_* が検証する。
    /// </remarks>
    [Test]
    public void ADataErrorOnAnEncryptedEntryAfterThePasswordWasAsked_IsWrongPassword()
    {
        using var reader = new ArchiveReader(GetSource("Password.7z"), "password");
        var target = reader.Items.First(e => !e.IsDirectory && e.Encrypted);
        using var cb = new ExtractCallback(string.Empty, reader.Items, reader.Items.Count, null)
        {
            Password = new PasswordQuery("password"),
        };
        cb.CryptoGetTextPassword(out _);
        cb.GetStream((uint)target.Index, out _, AskMode.Test);
        cb.PrepareOperation(AskMode.Test);

        var result = cb.SetOperationResult(SevenZipCode.DataError);

        Assert.That(result, Is.EqualTo((int)SevenZipCode.WrongPassword));
    }

    #endregion

    #region COM reference count (R10)

    /// <summary>
    /// CreateObject で得た COM ポインタを ComWrappers でラップし、ReleaseComWrapper で解放すると、
    /// ネイティブ側の参照が残らない。
    /// </summary>
    /// <remarks>
    /// TryGetComInstance で +1 した観測用参照を最後に Release し、その戻り値
    /// (= 残りの参照数) が 0 であることを確認する。1 以上なら呼び出し側の参照が
    /// 余分に残っている (リーク)。
    /// </remarks>
    [Test]
    public void ComWrapper_Release_LeavesNoNativeReference()
    {
        using var lease = SevenZipLibrary.Acquire();
        var core = lease.GetInArchive(Format.Zip);
        Assert.That(ComWrappers.TryGetComInstance(core, out var pointer), Is.True);
        lease.ReleaseComWrapper(core);

        Assert.That(Marshal.Release(pointer), Is.Zero);
    }

    /// <summary>QueryInterface で得たインタフェースのラッパーも、本体と一緒に解放すると、ネイティブ側の参照が残らない。</summary>
    [Test]
    public void ComWrapper_ReleaseAfterQueryInterface_LeavesNoNativeReference()
    {
        using var lease = SevenZipLibrary.Acquire();
        var zip = lease.GetInArchive(Format.Zip);
        var props = lease.QueryInterface<ISetProperties>(zip);
        Assert.That(ComWrappers.TryGetComInstance(zip, out var pointer), Is.True);
        lease.ReleaseComWrapper(props);
        lease.ReleaseComWrapper(zip);

        Assert.That(Marshal.Release(pointer), Is.Zero);
    }

    #endregion

    #region Entry metadata

    /// <summary>サイズを 32 ビットで返す形式 (ARJ・CAB) でも、Length は展開後のサイズになる。</summary>
    [TestCase("Sample.arj")]
    [TestCase("Sample.cab")]
    public void ASizeReturnedAsUInt32_IsReadIntoLength(string name)
    {
        var dest = Get(nameof(ASizeReturnedAsUInt32_IsReadIntoLength), name);
        using var reader = new ArchiveReader(GetSource(name));

        reader.Save(dest);

        var files = reader.Items.Where(e => !e.IsDirectory).ToList();
        Assert.That(files.Select(e => e.Length),
            Is.EqualTo(files.Select(e => new FileInfo(Path.Combine(dest, e.FullName)).Length)));
    }

    /// <summary>パスを持たない複数エントリの書庫は、拡張子を除いた名前が書庫拡張子でも、同じ名前にならない。</summary>
    [Test]
    public void PathlessEntries_OfAnArchiveWithANestedExtension_HaveDistinctNames()
    {
        var src = Get(nameof(PathlessEntries_OfAnArchiveWithANestedExtension_HaveDistinctNames), "Sample.swf.flv");
        Directory.CreateDirectory(Path.GetDirectoryName(src));
        File.Copy(GetSource("Sample.flv"), src);

        using var reader = new ArchiveReader(src);

        Assert.That(reader.Items.Select(e => e.FullName),
            Is.EqualTo(Enumerable.Range(0, reader.Items.Count).Select(i => i == 0 ? "Sample.swf" : $"Sample.swf({i})")));
    }

    /// <summary>親ディレクトリが子より先に並ぶ書庫でも、ディレクトリの更新日時と読み取り専用属性は書庫内の値になる。</summary>
    [Test]
    public void DirectoryTimes_SurviveTheCreationOfLaterChildren()
    {
        var dest = Get(nameof(DirectoryTimes_SurviveTheCreationOfLaterChildren));
        var time = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Local);
        var names = new[] { "a/", "a/b/", "a/b/c.txt" };
        using var archive = new MemoryStream();
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in names)
            {
                var entry = zip.CreateEntry(name);
                entry.LastWriteTime = time;
                if (name.EndsWith('/')) entry.ExternalAttributes = (int)(FileAttributes.Directory | FileAttributes.ReadOnly);
                else
                {
                    using var writer = new StreamWriter(entry.Open());
                    writer.Write("c");
                }
            }
        }
        archive.Position = 0;
        var folders = new[] { new DirectoryInfo(Path.Combine(dest, "a")), new DirectoryInfo(Path.Combine(dest, "a", "b")) };

        try
        {
            using var reader = new ArchiveReader(archive);
            reader.Save(dest);

            Assert.That(folders.Select(e => (e.LastWriteTime, e.Attributes.HasFlag(FileAttributes.ReadOnly))),
                Is.EqualTo(new[] { (time, true), (time, true) }));
        }
        finally
        {
            foreach (var folder in folders.Where(e => Directory.Exists(e.FullName)))
                File.SetAttributes(folder.FullName, FileAttributes.Directory);
        }
    }

    #endregion

    #region Helpers

    /// <summary>
    /// FNAME を持たない gzip (1000 バイトの 'z') の Stream (先頭へ巻き戻し済み) と、その展開内容を返す。
    /// </summary>
    private static MemoryStream NamelessGZip(out byte[] payload)
    {
        payload = Encoding.UTF8.GetBytes(new string('z', 1000));
        var src = new MemoryStream();
        using (var gz = new GZipStream(src, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) gz.Write(payload);
        src.Position = 0;
        return src;
    }

    /// <summary>
    /// root ("dest") 配下の in.txt と、前方一致だけの別ディレクトリ ("dest2") の out.txt を作り、そのパスを返す。
    /// </summary>
    private (string Root, string Inside, string Outside) RootLayout(string name)
    {
        var baseDir = Get(name);
        var root    = Path.Combine(baseDir, "dest");
        var inside  = Path.Combine(root, "in.txt");
        var outside = Path.Combine(baseDir, "dest2", "out.txt");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.GetDirectoryName(outside));
        File.WriteAllText(inside, "in");
        File.WriteAllText(outside, "out");
        return (root, inside, outside);
    }

    /// <summary>
    /// 例外とその InnerException / AggregateException の子を列挙する。
    /// </summary>
    private static System.Collections.Generic.IEnumerable<Exception> Chain(Exception src)
    {
        if (src is null) yield break;
        yield return src;
        if (src is AggregateException agg)
        {
            foreach (var e in agg.InnerExceptions.SelectMany(Chain)) yield return e;
        }
        else foreach (var e in Chain(src.InnerException)) yield return e;
    }

    /// <summary>
    /// 展開時に入力の読み取りが確実に発生するよう、非圧縮性データの 7z を作る。
    /// (7z はヘッダーを open 時に、データ本体を Extract 時に読む)
    /// </summary>
    private static byte[] CreateStoredSevenZip()
    {
        var payload = new byte[256 * 1024];
        new Random(7).NextBytes(payload);

        using var archive = new MemoryStream();
        using (var writer = new ArchiveWriter(Format.SevenZip))
        {
            using var input = new MemoryStream(payload);
            writer.Add(input, "payload.bin");
            writer.Save(archive);
        }
        return archive.ToArray();
    }

    /// <summary>
    /// <see cref="Failure"/> が設定されている間だけ Read で例外を投げる Stream。
    /// </summary>
    private sealed class FailingReadStream(byte[] buffer) : MemoryStream(buffer)
    {
        public Exception Failure { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Failure is not null) throw Failure;
            return base.Read(buffer, offset, count);
        }

        public override int Read(Span<byte> buffer)
        {
            if (Failure is not null) throw Failure;
            return base.Read(buffer);
        }
    }

    /// <summary>
    /// シーク不可で、Dispose されたかどうかを観測できる Stream。
    /// </summary>
    private sealed class NonSeekableStream(byte[] buffer) : MemoryStream(buffer)
    {
        public bool IsDisposed { get; private set; }
        public override bool CanSeek => false;
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }

    #endregion
}
