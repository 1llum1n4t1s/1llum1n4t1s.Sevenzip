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
using System.Runtime.InteropServices;
namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// UpdateCallback を、7z.dll を使わず 7-Zip と同じ順序で直接呼んで検証するテスト。
/// GetUpdateItemInfo / GetProperty は更新プランから 7-Zip へ返す値を決め、
/// GetStream は入力ファイルを開き、Dispose は開いたストリームと一時コピーを片付ける。
/// </summary>
[TestFixture]
internal class UpdateCallbackTest : FileFixture
{
    [TearDown]
    public void RestoreIo() => Io.Configure(new());

    #region GetUpdateItemInfo

    /// <summary>保持するエントリは、データもプロパティも既存のものを使う。</summary>
    [Test]
    public void AKeptEntry_CopiesTheDataAndTheProperties()
    {
        using var callback = CreatePlanned();

        Assert.That(GetUpdateItemInfo(callback, 0), Is.EqualTo((0, 0, 0, 0u)));
    }

    /// <summary>置換するエントリは、新しいデータとプロパティを要求し、元のインデックスを返す。</summary>
    [Test]
    public void AReplacedEntry_RequestsNewDataAndPropertiesForTheOriginalIndex()
    {
        using var callback = CreatePlanned();

        Assert.That(GetUpdateItemInfo(callback, 1), Is.EqualTo((0, 1, 1, 1u)));
    }

    /// <summary>改名するエントリは、データは既存のまま、プロパティだけ新しい値を要求する。</summary>
    [Test]
    public void ARenamedEntry_RequestsNewPropertiesOnly()
    {
        using var callback = CreatePlanned();

        Assert.That(GetUpdateItemInfo(callback, 2), Is.EqualTo((0, 0, 1, 2u)));
    }

    /// <summary>追加するエントリは、新しいデータとプロパティを要求し、元のインデックスを持たない。</summary>
    [Test]
    public void AnAddedEntry_RequestsNewDataAndPropertiesWithoutAnOriginalIndex()
    {
        using var callback = CreatePlanned();

        Assert.That(GetUpdateItemInfo(callback, 3), Is.EqualTo((0, 1, 1, uint.MaxValue)));
    }

    /// <summary>更新プランが無い新規作成では、すべてのエントリが新しいデータとプロパティを要求する。</summary>
    [Test]
    public void WithoutAPlan_EveryEntryIsNew()
    {
        using var callback = new UpdateCallback([new RawEntity("dummy", "a.txt")], new RecordingProgress());

        Assert.That(GetUpdateItemInfo(callback, 0), Is.EqualTo((0, 1, 1, uint.MaxValue)));
    }

    /// <summary>エントリが切り替わったときだけ、そのエントリの準備を 1 回報告する。</summary>
    [Test]
    public void ANewEntry_ReportsPrepareOncePerEntry()
    {
        var progress = new RecordingProgress();
        using var callback = CreatePlanned(progress);

        GetUpdateItemInfo(callback, 1);
        GetUpdateItemInfo(callback, 1);
        GetUpdateItemInfo(callback, 3);

        Assert.That(
            progress.Reports.Select(e => (e.State, (e.Target as RawEntity)?.RelativeName, e.Count)),
            Is.EqualTo(new[]
            {
                (ProgressState.Prepare, "b.txt", 2L),
                (ProgressState.Prepare, "d.txt", 4L),
            }));
    }

    /// <summary>準備の報告先が Cancel を立てたら、Cancel を返す。</summary>
    [Test]
    public void ACancellingAggregator_ReturnsCancelFromGetUpdateItemInfo()
    {
        using var callback = CreatePlanned(new RecordingProgress { Handler = e => e.Cancel = true });

        Assert.That(GetUpdateItemInfo(callback, 1).Code, Is.EqualTo((int)SevenZipCode.Cancel));
    }

    #endregion

    #region GetProperty of new entries

    /// <summary>Path は、アーカイブ内の相対名を文字列で返す。</summary>
    [Test]
    public void Path_IsTheRelativeName()
    {
        using var callback = CreateWithFile(nameof(Path_IsTheRelativeName), 3);

        Assert.That(GetProperty(callback, 0, ItemPropId.Path), Is.EqualTo((0, VarEnum.VT_BSTR, (object)"a.bin")));
    }

    /// <summary>Attributes は、ファイル属性を uint で返す。</summary>
    [Test]
    public void Attributes_AreTheFileAttributes()
    {
        using var callback = CreateWithFile(nameof(Attributes_AreTheFileAttributes), 3);

        Assert.That(
            GetProperty(callback, 0, ItemPropId.Attributes),
            Is.EqualTo((0, VarEnum.VT_UI4, (object)(uint)(FileAttributes.Hidden | FileAttributes.Archive))));
    }

    /// <summary>IsDirectory は、ファイルなら false を返す。</summary>
    [Test]
    public void IsDirectory_OfAFile_IsFalse()
    {
        using var callback = CreateWithFile(nameof(IsDirectory_OfAFile_IsFalse), 3);

        Assert.That(GetProperty(callback, 0, ItemPropId.IsDirectory), Is.EqualTo((0, VarEnum.VT_BOOL, (object)false)));
    }

    /// <summary>IsDirectory は、フォルダーなら true を返す。</summary>
    [Test]
    public void IsDirectory_OfAFolder_IsTrue()
    {
        var folder = Path.Combine(Get(nameof(IsDirectory_OfAFolder_IsTrue)), "folder");
        Directory.CreateDirectory(folder);
        using var callback = new UpdateCallback([new RawEntity(folder, "folder")], new RecordingProgress());

        Assert.That(GetProperty(callback, 0, ItemPropId.IsDirectory), Is.EqualTo((0, VarEnum.VT_BOOL, (object)true)));
    }

    /// <summary>IsAnti は、常に false を返す。</summary>
    [Test]
    public void IsAnti_IsAlwaysFalse()
    {
        using var callback = CreateWithFile(nameof(IsAnti_IsAlwaysFalse), 3);

        Assert.That(GetProperty(callback, 0, ItemPropId.IsAnti), Is.EqualTo((0, VarEnum.VT_BOOL, (object)false)));
    }

    /// <summary>Size は、ファイルの長さを ulong で返す。</summary>
    [Test]
    public void Size_IsTheFileLength()
    {
        using var callback = CreateWithFile(nameof(Size_IsTheFileLength), 3);

        Assert.That(GetProperty(callback, 0, ItemPropId.Size), Is.EqualTo((0, VarEnum.VT_UI8, (object)3UL)));
    }

    /// <summary>CreationTime は、ファイルの作成日時を FILETIME で返す。</summary>
    [Test]
    public void CreationTime_IsTheFileCreationTime()
    {
        using var callback = CreateWithFile(nameof(CreationTime_IsTheFileCreationTime), 3);

        Assert.That(
            GetProperty(callback, 0, ItemPropId.CreationTime),
            Is.EqualTo((0, VarEnum.VT_FILETIME, (object)Created.ToLocalTime())));
    }

    /// <summary>LastAccessTime は、ファイルの最終アクセス日時を FILETIME で返す。</summary>
    [Test]
    public void LastAccessTime_IsTheFileAccessTime()
    {
        using var callback = CreateWithFile(nameof(LastAccessTime_IsTheFileAccessTime), 3);

        Assert.That(
            GetProperty(callback, 0, ItemPropId.LastAccessTime),
            Is.EqualTo((0, VarEnum.VT_FILETIME, (object)Accessed.ToLocalTime())));
    }

    /// <summary>LastWriteTime は、ファイルの最終更新日時を FILETIME で返す。</summary>
    [Test]
    public void LastWriteTime_IsTheFileWriteTime()
    {
        using var callback = CreateWithFile(nameof(LastWriteTime_IsTheFileWriteTime), 3);

        Assert.That(
            GetProperty(callback, 0, ItemPropId.LastWriteTime),
            Is.EqualTo((0, VarEnum.VT_FILETIME, (object)Written.ToLocalTime())));
    }

    /// <summary>コメントがあれば、Comment は文字列で返す。</summary>
    [Test]
    public void Comment_IsReturnedWhenSet()
    {
        using var callback = CreateWithFile(nameof(Comment_IsReturnedWhenSet), 3, comment: "memo");

        Assert.That(GetProperty(callback, 0, ItemPropId.Comment), Is.EqualTo((0, VarEnum.VT_BSTR, (object)"memo")));
    }

    /// <summary>コメントが無ければ、Comment は空値を返す。</summary>
    [Test]
    public void Comment_IsEmptyWhenNotSet()
    {
        using var callback = CreateWithFile(nameof(Comment_IsEmptyWhenNotSet), 3);

        Assert.That(GetProperty(callback, 0, ItemPropId.Comment), Is.EqualTo((0, VarEnum.VT_EMPTY, (object)null)));
    }

    /// <summary>未知のプロパティは、空値を返す。</summary>
    [Test]
    public void AnUnknownProperty_IsEmpty()
    {
        using var callback = CreateWithFile(nameof(AnUnknownProperty_IsEmpty), 3);

        Assert.That(GetProperty(callback, 0, ItemPropId.Crc), Is.EqualTo((0, VarEnum.VT_EMPTY, (object)null)));
    }

    /// <summary>項目の範囲外のインデックスは、Unavailable を返す。</summary>
    [Test]
    public void AnIndexOutOfTheItems_IsUnavailable()
    {
        using var callback = CreateWithFile(nameof(AnIndexOutOfTheItems_IsUnavailable), 3);

        Assert.That(
            GetProperty(callback, 1, ItemPropId.Path),
            Is.EqualTo(((int)SevenZipCode.Unavailable, VarEnum.VT_EMPTY, (object)null)));
    }

    /// <summary>エントリが切り替わったときだけ、そのエントリの準備を 1 回報告する。</summary>
    [Test]
    public void GetProperty_ReportsPrepareOncePerEntry()
    {
        var progress = new RecordingProgress();
        using var callback = CreateWithFile(nameof(GetProperty_ReportsPrepareOncePerEntry), 3, progress);

        GetProperty(callback, 0, ItemPropId.Path);
        GetProperty(callback, 0, ItemPropId.Size);

        Assert.That(
            progress.Reports.Select(e => (e.State, (e.Target as RawEntity)?.RelativeName, e.Count)),
            Is.EqualTo(new[] { (ProgressState.Prepare, "a.bin", 1L) }));
    }

    /// <summary>準備の報告先が Cancel を立てたら、Cancel を返す。</summary>
    [Test]
    public void ACancellingAggregator_ReturnsCancelFromGetProperty()
    {
        var progress = new RecordingProgress { Handler = e => e.Cancel = true };
        using var callback = CreateWithFile(nameof(ACancellingAggregator_ReturnsCancelFromGetProperty), 3, progress);

        Assert.That(GetProperty(callback, 0, ItemPropId.Path).Code, Is.EqualTo((int)SevenZipCode.Cancel));
    }

    #endregion

    #region GetProperty of planned entries

    /// <summary>保持するエントリは、プロパティを空値にして成功を返す（7-Zip は既存を使うので呼ばない想定）。</summary>
    [Test]
    public void AKeptEntry_HasEmptyProperties()
    {
        using var callback = CreatePlanned();

        Assert.That(GetProperty(callback, 0, ItemPropId.Path), Is.EqualTo((0, VarEnum.VT_EMPTY, (object)null)));
    }

    /// <summary>置換するエントリは、新しいアイテムのプロパティを返す。</summary>
    [Test]
    public void AReplacedEntry_HasThePropertiesOfTheNewItem()
    {
        using var callback = CreatePlanned();

        Assert.That(GetProperty(callback, 1, ItemPropId.Path), Is.EqualTo((0, VarEnum.VT_BSTR, (object)"b.txt")));
    }

    /// <summary>改名するエントリの Path は、新しい名前を返す。</summary>
    [Test]
    public void ARenamedEntry_HasTheNewPath()
    {
        using var callback = CreatePlanned();

        Assert.That(GetProperty(callback, 2, ItemPropId.Path), Is.EqualTo((0, VarEnum.VT_BSTR, (object)"c2.txt")));
    }

    /// <summary>更新元が無ければ、改名するエントリの Path 以外のプロパティは空値になる。</summary>
    [Test]
    public void ARenamedEntry_WithoutASource_HasEmptyOtherProperties()
    {
        using var callback = CreatePlanned();

        Assert.That(GetProperty(callback, 2, ItemPropId.Size), Is.EqualTo((0, VarEnum.VT_EMPTY, (object)null)));
    }

    /// <summary>更新元があれば、改名するエントリの Path 以外のプロパティは、更新元の元エントリの値になる。</summary>
    [Test]
    public void ARenamedEntry_HasTheOtherPropertiesOfTheSourceEntry()
    {
        var source = new FakeInArchive();
        source.Values[(2u, ItemPropId.Size)] = 99UL;
        using var callback = CreatePlanned(source: source);

        Assert.That(GetProperty(callback, 2, ItemPropId.Size), Is.EqualTo((0, VarEnum.VT_UI8, (object)99UL)));
    }

    /// <summary>更新元の取得が SevenZipException で失敗したら、その Code を返す。</summary>
    [Test]
    public void ASourceFailureWithACode_ReturnsTheCode()
    {
        var source = new FakeInArchive { Failure = (_, _) => new SevenZipException(SevenZipCode.DataError) };
        using var callback = CreatePlanned(source: source);

        Assert.That(
            GetProperty(callback, 2, ItemPropId.Size).Code,
            Is.EqualTo((int)SevenZipCode.DataError));
    }

    /// <summary>更新元の取得がその他の例外で失敗したら、UnknownError を返す。</summary>
    [Test]
    public void AnotherSourceFailure_ReturnsUnknownError()
    {
        var source = new FakeInArchive { Failure = (_, _) => new InvalidOperationException() };
        using var callback = CreatePlanned(source: source);

        Assert.That(
            GetProperty(callback, 2, ItemPropId.Size).Code,
            Is.EqualTo((int)SevenZipCode.UnknownError));
    }

    /// <summary>更新元の取得の失敗は、キャンセル扱いにならないよう Exceptions へ積む。</summary>
    [Test]
    public void ASourceFailure_IsPushed()
    {
        var error = new InvalidOperationException("source");
        var source = new FakeInArchive { Failure = (_, _) => error };
        using var callback = CreatePlanned(source: source);
        GetProperty(callback, 2, ItemPropId.Size);

        Assert.That(callback.Exceptions, Is.EqualTo(new[] { error }));
    }

    #endregion

    #region GetStream and locked files

    /// <summary>別プロセスが書き込み中のファイルは、一時ディレクトリへコピーして開く。</summary>
    [Test]
    public void ALockedFile_IsCopiedToATemporaryDirectory()
    {
        var path = CreateFile(nameof(ALockedFile_IsCopiedToATemporaryDirectory), [1, 2, 3]);
        using var locker = Lock(path);
        var before = TemporaryDirectories();
        using var callback = new UpdateCallback([new RawEntity(path, "a.bin")], new RecordingProgress());

        var code = callback.GetStream(0, out var stream);
        var copy = Directory.GetFiles(TemporaryDirectories().Except(before).Single()).Single();

        Assert.That(
            (code, stream is not null, File.ReadAllBytes(copy)),
            Is.EqualTo((0, true, new byte[] { 1, 2, 3 })));
    }

    /// <summary>一時コピーのファイル名は、GUID と元のファイル名になる。</summary>
    [Test]
    public void ACopyOfALockedFile_IsNamedWithAGuidAndTheOriginalName()
    {
        var path = CreateFile(nameof(ACopyOfALockedFile_IsNamedWithAGuidAndTheOriginalName), [1, 2, 3]);
        using var locker = Lock(path);
        var before = TemporaryDirectories();
        using var callback = new UpdateCallback([new RawEntity(path, "a.bin")], new RecordingProgress());
        callback.GetStream(0, out _);

        var copy = Directory.GetFiles(TemporaryDirectories().Except(before).Single()).Single();

        Assert.That(Path.GetFileName(copy), Does.Match("^[0-9a-f]{32}_a\\.bin$"));
    }

    /// <summary>長い名前のロック中ファイルは、255 文字に収まるよう先頭を切り詰めた名前でコピーする。</summary>
    [TestCase("a", 240, "")]
    [TestCase("\U0001F600", 120, "a")]
    public void ACopyOfALockedFileWithALongName_FitsInAFileName(string unit, int count, string suffix)
    {
        var name = string.Concat(Enumerable.Repeat(unit, count)) + suffix + ".bin";
        var path = CreateFile(nameof(ACopyOfALockedFileWithALongName_FitsInAFileName) + count, [1, 2, 3], name);
        using var locker = Lock(path);
        var before = TemporaryDirectories();
        using var callback = new UpdateCallback([new RawEntity(path, "a.bin")], new RecordingProgress());
        callback.GetStream(0, out _);

        var copy = Path.GetFileName(Directory.GetFiles(TemporaryDirectories().Except(before).Single()).Single());

        Assert.That((copy.Length <= 255, copy.EndsWith(".bin"), char.IsLowSurrogate(copy[33])),
            Is.EqualTo((true, true, false)));
    }

    /// <summary>一時ディレクトリの名前は、SevenZip_ と GUID になる。</summary>
    [Test]
    public void TheTemporaryDirectory_IsNamedWithAGuid()
    {
        var path = CreateFile(nameof(TheTemporaryDirectory_IsNamedWithAGuid), [1, 2, 3]);
        using var locker = Lock(path);
        var before = TemporaryDirectories();
        using var callback = new UpdateCallback([new RawEntity(path, "a.bin")], new RecordingProgress());
        callback.GetStream(0, out _);

        var directory = TemporaryDirectories().Except(before).Single();

        Assert.That(Path.GetFileName(directory), Does.Match("^SevenZip_[0-9a-f]{32}$"));
    }

    /// <summary>空のロック中ファイルは、空の一時コピーになる。</summary>
    [Test]
    public void AnEmptyLockedFile_IsCopiedAsAnEmptyFile()
    {
        var path = CreateFile(nameof(AnEmptyLockedFile_IsCopiedAsAnEmptyFile), []);
        using var locker = Lock(path);
        var before = TemporaryDirectories();
        using var callback = new UpdateCallback([new RawEntity(path, "a.bin")], new RecordingProgress());
        callback.GetStream(0, out _);

        var copy = Directory.GetFiles(TemporaryDirectories().Except(before).Single()).Single();

        Assert.That(new FileInfo(copy).Length, Is.EqualTo(0L));
    }

    /// <summary>複数のロック中ファイルは、同じ一時ディレクトリへコピーする。</summary>
    [Test]
    public void TwoLockedFiles_ShareOneTemporaryDirectory()
    {
        var first = CreateFile(nameof(TwoLockedFiles_ShareOneTemporaryDirectory), [1], "first.bin");
        var second = CreateFile(nameof(TwoLockedFiles_ShareOneTemporaryDirectory), [2], "second.bin");
        using var locker1 = Lock(first);
        using var locker2 = Lock(second);
        var before = TemporaryDirectories();
        using var callback = new UpdateCallback(
            [new RawEntity(first, "first.bin"), new RawEntity(second, "second.bin")],
            new RecordingProgress());
        callback.GetStream(0, out _);
        callback.GetStream(1, out _);

        var directory = TemporaryDirectories().Except(before).Single();

        Assert.That(Directory.GetFiles(directory).Length, Is.EqualTo(2));
    }

    #endregion

    #region Dispose

    /// <summary>何も開いていないコールバックの Dispose は、何も投げない。</summary>
    [Test]
    public void Dispose_OfAnUnusedCallback_ThrowsNothing()
    {
        var callback = new UpdateCallback([new RawEntity("dummy", "a.bin")], new RecordingProgress());

        Assert.That(() => callback.Dispose(), Throws.Nothing);
    }

    /// <summary>Dispose は、開いた入力ファイルの共有ロックを解放する。</summary>
    [Test]
    public void Dispose_ReleasesTheInputFiles()
    {
        var path = CreateFile(nameof(Dispose_ReleasesTheInputFiles), [1, 2, 3]);
        var callback = new UpdateCallback([new RawEntity(path, "a.bin")], new RecordingProgress());
        callback.GetStream(0, out _);

        callback.Dispose();

        Assert.That(() => File.OpenWrite(path).Dispose(), Throws.Nothing);
    }

    /// <summary>Dispose は、ロック中ファイルの一時ディレクトリを削除する。</summary>
    [Test]
    public void Dispose_DeletesTheTemporaryDirectory()
    {
        var path = CreateFile(nameof(Dispose_DeletesTheTemporaryDirectory), [1, 2, 3]);
        using var locker = Lock(path);
        var before = TemporaryDirectories();
        var callback = new UpdateCallback([new RawEntity(path, "a.bin")], new RecordingProgress());
        callback.GetStream(0, out _);
        var directory = TemporaryDirectories().Except(before).Single();

        callback.Dispose();

        Assert.That(Directory.Exists(directory), Is.False);
    }

    /// <summary>1 件だけ閉じるのに失敗したら、その例外をそのまま投げる。</summary>
    [Test]
    public void Dispose_WithOneFailingStream_ThrowsItsException()
    {
        var error = new InvalidOperationException("first");
        var path = CreateFile(nameof(Dispose_WithOneFailingStream_ThrowsItsException), [1]);
        Io.Configure(new FailingOpenController(error));
        var callback = new UpdateCallback([new RawEntity(path, "a.bin")], new RecordingProgress());
        callback.GetStream(0, out _);

        var actual = Assert.Throws<InvalidOperationException>(() => callback.Dispose());

        Assert.That(actual, Is.SameAs(error));
    }

    /// <summary>2 件以上閉じるのに失敗したら、すべての例外を持つ AggregateException を投げる。</summary>
    [Test]
    public void Dispose_WithTwoFailingStreams_ThrowsAnAggregateException()
    {
        var error = new InvalidOperationException("failed");
        var first = CreateFile(nameof(Dispose_WithTwoFailingStreams_ThrowsAnAggregateException), [1], "first.bin");
        var second = CreateFile(nameof(Dispose_WithTwoFailingStreams_ThrowsAnAggregateException), [2], "second.bin");
        Io.Configure(new FailingOpenController(error));
        var callback = new UpdateCallback(
            [new RawEntity(first, "first.bin"), new RawEntity(second, "second.bin")],
            new RecordingProgress());
        callback.GetStream(0, out _);
        callback.GetStream(1, out _);

        var actual = Assert.Throws<AggregateException>(() => callback.Dispose());

        Assert.That(
            (actual.Message, actual.InnerExceptions.ToArray()),
            Is.EqualTo(("Multiple resources failed to dispose. (failed) (failed)", new Exception[] { error, error })));
    }

    #endregion

    #region Helpers

    private static readonly DateTime Created  = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly DateTime Accessed = new(2022, 3, 4, 5, 6, 7, DateTimeKind.Utc);
    private static readonly DateTime Written  = new(2021, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    /// <summary>
    /// 既存 3 件 (a, b, c) と新規 2 件 (b の置換、d の追加)、c の改名を持つ更新プランのコールバックを作る。
    /// エントリは 0: a (保持)、1: b (置換)、2: c (c2 へ改名)、3: d (追加) になる。
    /// </summary>
    private static UpdateCallback CreatePlanned(IProgress<Report> progress = null, IInArchive source = null)
    {
        var items = new List<RawEntity> { new("dummy", "b.txt"), new("dummy", "d.txt") };
        var plan = new UpdatePlan(
            3,
            i => new[] { "a.txt", "b.txt", "c.txt" }[i],
            items,
            removeSet: null,
            renameMap: new Dictionary<uint, string> { [2] = "c2.txt" });
        return new UpdateCallback(items, plan, existingBytes: 0, progress ?? new RecordingProgress())
        {
            Source = source,
        };
    }

    /// <summary>属性と日時を決めた 3 バイトのファイルを持つ、新規作成のコールバックを作る。</summary>
    private UpdateCallback CreateWithFile(string name, int length, IProgress<Report> progress = null, string comment = null)
    {
        var path = CreateFile(name, new byte[length]);
        File.SetCreationTimeUtc(path, Created);
        File.SetLastAccessTimeUtc(path, Accessed);
        File.SetLastWriteTimeUtc(path, Written);
        File.SetAttributes(path, FileAttributes.Hidden | FileAttributes.Archive);
        return new UpdateCallback(
            [new RawEntity(path, "a.bin") { Comment = comment }],
            progress ?? new RecordingProgress());
    }

    private string CreateFile(string name, byte[] content, string fileName = "a.bin")
    {
        var path = Path.Combine(Get(name), fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, content);
        return path;
    }

    /// <summary>別プロセスが書き込み中の状態を、共有を許す書き込みハンドルで再現する。</summary>
    private static FileStream Lock(string path) =>
        new(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);

    private static string[] TemporaryDirectories() =>
        Directory.GetDirectories(Path.GetTempPath(), "SevenZip_*");

    private static (int Code, int NewData, int NewProp, uint IndexInArchive) GetUpdateItemInfo(
        UpdateCallback callback, uint index)
    {
        var newdata = -1;
        var newprop = -1;
        var indexInArchive = 0xDEADu;
        var code = callback.GetUpdateItemInfo(index, ref newdata, ref newprop, ref indexInArchive);
        return (code, newdata, newprop, indexInArchive);
    }

    /// <summary>
    /// プロパティを取得し、値を読み取ってから、ネイティブの文字列バッファを解放する。
    /// stale が true なら、7-Zip が前の値を持ったまま渡す状況を作り、空値の期待を Clear の確認にする。
    /// </summary>
    private static (int Code, VarEnum Type, object Value) GetProperty(
        UpdateCallback callback, uint index, ItemPropId pid, bool stale = false)
    {
        var value = new PropVariant();
        if (stale) value.Set("stale");
        try
        {
            var code = callback.GetProperty(index, pid, ref value);
            return (code, value.VarType, value.Object);
        }
        finally { value.Clear(); }
    }

    private sealed class FailingOpenController(Exception error) : IoController
    {
        public override FileStream Open(string path) =>
            new FailingDisposeFileStream(path, error);
    }

    private sealed class FailingDisposeFileStream : FileStream
    {
        public FailingDisposeFileStream(string path, Exception error) :
            base(path, FileMode.Open, FileAccess.Read, FileShare.Read) => _error = error;

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) throw _error;
        }

        private readonly Exception _error;
    }

    #endregion
}
