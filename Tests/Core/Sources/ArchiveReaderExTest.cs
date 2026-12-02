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
namespace Cube.FileSystem.SevenZip.Tests;

/* ------------------------------------------------------------------------- */
///
/// ArchiveReaderExTest
///
/// <summary>
/// Provides additional tests for the ArchiveReader class.
/// </summary>
///
/* ------------------------------------------------------------------------- */
[TestFixture]
internal class ArchiveReaderExTest : FileFixture
{
    #region Tests

    /* --------------------------------------------------------------------- */
    ///
    /// WithFilter
    ///
    /// <summary>
    /// Tests the Extract method with filters.
    /// </summary>
    ///
    /// <remarks>
    /// SampleFilter.zip は UTF-8 フラグ (bit11) が立っていない SJIS (cp932) エンコードの
    /// エントリ名を持つ (生バイト列が cp932 でのみデコード可能なことを確認済み)。
    /// CodePage を明示しないと OS の非 Unicode プログラム用コードページ依存になり、
    /// 非 ja-JP 環境では「フィルタリング テスト用」が文字化けして検証が失敗する。
    /// </remarks>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void WithFilter()
    {
        var dest = Get(nameof(WithFilter));
        ExtractFiltered(dest, out _, out _);

        Assert.That(Listing(dest), Is.EqualTo(new[]
        {
            @"フィルタリング テスト用",
            @"フィルタリング テスト用\DS_Store.txt",
            @"フィルタリング テスト用\フィルタリングされないファイル.txt",
        }));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// WithFilter_RaisesNoEventForFilteredEntries
    ///
    /// <summary>
    /// フィルターで除外したエントリに対して FileExtracting / FileExtracted
    /// イベントが発生しないことを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void WithFilter_RaisesNoEventForFilteredEntries()
    {
        ExtractFiltered(Get(nameof(WithFilter_RaisesNoEventForFilteredEntries)),
            out var started, out var finished);

        Assert.That(started.Concat(finished).Where(name => FilteredNames.Any(name.EndsWith)), Is.Empty);
    }

    /* --------------------------------------------------------------------- */
    ///
    /// WithFilter_RaisesEventForUnfilteredEntries
    ///
    /// <summary>
    /// FileExtracting と FileExtracted が、同じエントリについて対で発生することを確認する。
    /// 上のイベントの検証が、イベントが 1 件も発生しないことで素通りしないようにする。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void WithFilter_RaisesEventForUnfilteredEntries()
    {
        ExtractFiltered(Get(nameof(WithFilter_RaisesEventForUnfilteredEntries)),
            out var started, out var finished);

        Assert.That(started, Is.EqualTo(finished).And.Not.Empty);
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Cancel
    ///
    /// <summary>
    /// Tests to cancel on password request.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Cancel()
    {
        var query = new Query<string>(e => e.Cancel = true);
        using var archive = new ArchiveReader(GetSource("Password.7z"), query);

        Assert.That(() => archive.Save(Get(nameof(Cancel)), new Counter()),
            Throws.TypeOf<OperationCanceledException>());
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Cancel_CompletesEntriesThatNeedNoPassword
    ///
    /// <summary>
    /// Tests the number of the entries which are completed before the
    /// cancellation of the password request.
    /// </summary>
    ///
    /// <remarks>
    /// A 0-byte file will complete the decompression without a password,
    /// so the Extracted event will be fired once.
    /// </remarks>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Cancel_CompletesEntriesThatNeedNoPassword()
    {
        var query = new Query<string>(e => e.Cancel = true);
        var cnt   = new Counter();
        using var archive = new ArchiveReader(GetSource("Password.7z"), query);

        try { archive.Save(Get(nameof(Cancel_CompletesEntriesThatNeedNoPassword)), cnt); }
        catch (OperationCanceledException) { /* 検証は Cancel で行う */ }

        Assert.That(cnt.Results[ProgressState.Success], Is.EqualTo(2));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Error_UnknownFormat
    ///
    /// <summary>
    /// Tests the constructor with an unknown format file.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Error_UnknownFormat() => Assert.That(
        () => new ArchiveReader(GetSource("Sample.txt")),
        Throws.TypeOf<UnknownFormatException>()
    );

    /* --------------------------------------------------------------------- */
    ///
    /// Error_Permission
    ///
    /// <summary>
    /// Tests the Extract method on a file that is not writable.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Error_Permission()
    {
        var dest = Get(nameof(Error_Permission));
        var locked = Io.Combine(dest, @"Sample\Foo.txt");

        Io.Copy(GetSource("Sample.txt"), locked, true);

        using var ss = Io.Open(locked);
        using var archive = new ArchiveReader(GetSource("Sample.zip"), "");

        Assert.That(() => archive.Save(dest), Throws.TypeOf<SevenZipException>());
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Error_MultiVolume
    ///
    /// <summary>
    /// Checks the behavior when decompression of a multi volume archive
    /// fails.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Error_MultiVolume()
    {
        var dest = Get(nameof(Error_MultiVolume));
        for (var i = 1; i < 4; ++i)
        {
            var name = $"SampleVolume.rar.{i:000}";
            Io.Copy(GetSource(name), Io.Combine(dest, name), true);
        }

        var src = Io.Combine(dest, "SampleVolume.rar.001");
        using var archive = new ArchiveReader(src);

        // マルチボリュームの欠落はデータ起因の失敗であり、ユーザー主導のキャンセルではない。
        // ThrowIfError は「Cancel コード + Exceptions に積まれた実例外」を失敗として扱うため、
        // OperationCanceledException ではなく SevenZipException(Cancel) が、内側に本当の原因
        // (SevenZipException: DataError 等) を内包した形で送出される。
        // （旧実装は OperationCanceledException で包み、本当の失敗をキャンセルと誤認していた。）
        Assert.That(() => archive.Save(dest), Throws
            .TypeOf<SevenZipException>()
            .And
            .InnerException
            .TypeOf<SevenZipException>()
        );
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Error_IncorrectPassword
    ///
    /// <summary>
    /// Tests the Extract method with an incorrect password.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [TestCase("Password.7z", "")]
    [TestCase("Password.7z", "incorrect")]
    public void Error_IncorrectPassword(string filename, string password)
    {
        var src = GetSource(filename);
        using var archive = new ArchiveReader(src, password);

        Assert.That(() => archive.Save(Get(nameof(Error_IncorrectPassword), filename, $"[{password}]")),
            Throws.TypeOf<EncryptionException>());
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Save_IndicesInDescendingOrder_ExtractsEveryTarget
    ///
    /// <summary>
    /// 昇順でないインデックス配列を渡しても、対象がすべて展開されることを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Save_IndicesInDescendingOrder_ExtractsEveryTarget()
    {
        var dest = Get(nameof(Save_IndicesInDescendingOrder_ExtractsEveryTarget));
        using (var archive = new ArchiveReader(GetSource("Sample.zip")))
        {
            archive.Save(dest, [IndexOf(archive, "Foo.txt"), IndexOf(archive, "Bar.txt")], null);
        }

        Assert.That(Listing(dest), Is.EqualTo(new[] { "Sample", @"Sample\Bar.txt", @"Sample\Foo.txt" }));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Save_DuplicatedIndices_ExtractsTargetOnce
    ///
    /// <summary>
    /// 重複を含むインデックス配列を渡しても、対象が 1 回だけ展開されることを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Save_DuplicatedIndices_ExtractsTargetOnce()
    {
        var dest = Get(nameof(Save_DuplicatedIndices_ExtractsTargetOnce));
        var cnt  = new Counter();
        using (var archive = new ArchiveReader(GetSource("Sample.zip")))
        {
            var foo = IndexOf(archive, "Foo.txt");
            archive.Save(dest, [foo, foo, foo], cnt);
        }

        Assert.That(cnt.Results[ProgressState.Success], Is.EqualTo(1));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Save_AfterDispose_ThrowsObjectDisposed
    ///
    /// <summary>
    /// Dispose 後の Save が ObjectDisposedException になることを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Save_AfterDispose_ThrowsObjectDisposed()
    {
        var archive = new ArchiveReader(GetSource("Sample.zip"));
        archive.Dispose();

        Assert.That(() => archive.Save(Get(nameof(Save_AfterDispose_ThrowsObjectDisposed))),
            Throws.TypeOf<ObjectDisposedException>());
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Extract_AfterDispose_ThrowsObjectDisposed
    ///
    /// <summary>
    /// Dispose 後の Extract が ObjectDisposedException になることを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Extract_AfterDispose_ThrowsObjectDisposed()
    {
        var archive = new ArchiveReader(GetSource("Sample.zip"));
        archive.Dispose();

        Assert.That(() => archive.Extract(0, new MemoryStream()), Throws.TypeOf<ObjectDisposedException>());
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Extract_NullOutput_ThrowsArgumentNull
    ///
    /// <summary>
    /// 出力 Stream に null を渡すと ArgumentNullException になることを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Extract_NullOutput_ThrowsArgumentNull()
    {
        using var archive = new ArchiveReader(GetSource("Sample.zip"));

        Assert.That(() => archive.Extract(0, null), Throws.TypeOf<ArgumentNullException>());
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Extract_NullOutputs_ThrowsArgumentNull
    ///
    /// <summary>
    /// 出力の辞書に null を渡すと ArgumentNullException になることを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Extract_NullOutputs_ThrowsArgumentNull()
    {
        using var archive = new ArchiveReader(GetSource("Sample.zip"));

        Assert.That(() => archive.Extract((IReadOnlyDictionary<int, Stream>)null),
            Throws.TypeOf<ArgumentNullException>());
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Extract_NoOutputs_DoesNothing
    ///
    /// <summary>
    /// 出力の辞書が空のとき、進捗を一度も報告せずに終わることを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Extract_NoOutputs_DoesNothing()
    {
        var cnt = new Counter();
        using (var archive = new ArchiveReader(GetSource("Sample.zip")))
        {
            archive.Extract(new Dictionary<int, Stream>(), cnt);
        }

        Assert.That(cnt.Results.Values, Is.All.EqualTo(0));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Open_UnknownFormat_ClosesOwnedStream
    ///
    /// <summary>
    /// 形式が判定できない Stream を leaveOpen=false で渡すと、構築の失敗時に
    /// Stream が閉じられることを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Open_UnknownFormat_ClosesOwnedStream()
    {
        using var src = new MemoryStream("plain text"u8.ToArray());
        Assert.That(() => new ArchiveReader(src, leaveOpen: false), Throws.TypeOf<UnknownFormatException>());

        Assert.That(src.CanRead, Is.False);
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Open_UnknownFormat_KeepsBorrowedStream
    ///
    /// <summary>
    /// 形式が判定できない Stream を leaveOpen=true で渡したときは、構築の失敗時にも
    /// Stream を閉じないことを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Open_UnknownFormat_KeepsBorrowedStream()
    {
        using var src = new MemoryStream("plain text"u8.ToArray());
        Assert.That(() => new ArchiveReader(src, leaveOpen: true), Throws.TypeOf<UnknownFormatException>());

        Assert.That(src.CanRead, Is.True);
    }

    #endregion

    #region Others

    /* --------------------------------------------------------------------- */
    ///
    /// FilteredNames
    ///
    /// <summary>
    /// Gets the names which are excluded by the filter of <see cref="WithFilter"/>.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private static readonly string[] FilteredNames = [".DS_Store", "Thumbs.db", "__MACOSX", "desktop.ini"];

    /* --------------------------------------------------------------------- */
    ///
    /// ExtractFiltered
    ///
    /// <summary>
    /// SampleFilter.zip を <see cref="FilteredNames"/> のフィルターで展開し、
    /// 発生したイベントの対象名を返す。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private void ExtractFiltered(string dest, out List<string> started, out List<string> finished)
    {
        var opts = new ArchiveOption
        {
            Filter   = Filter.From(FilteredNames),
            CodePage = CodePage.Japanese,
        };

        var s = new List<string>();
        var f = new List<string>();

        using (var archive = new ArchiveReader(GetSource("SampleFilter.zip"), opts))
        {
            archive.FileExtracting += (_, e) => s.Add(e.Target?.FullName ?? string.Empty);
            archive.FileExtracted  += (_, e) => f.Add(e.Target?.FullName ?? string.Empty);
            archive.Save(dest);
        }

        started  = s;
        finished = f;
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Listing
    ///
    /// <summary>
    /// 指定したディレクトリ配下の全エントリを、相対パスの昇順で返す。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private static IList<string> Listing(string dest) => Directory
        .EnumerateFileSystemEntries(dest, "*", SearchOption.AllDirectories)
        .Select(e => Path.GetRelativePath(dest, e))
        .Order(StringComparer.Ordinal)
        .ToList();

    /* --------------------------------------------------------------------- */
    ///
    /// IndexOf
    ///
    /// <summary>
    /// 指定した名前で終わるエントリのインデックスを取得する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private static uint IndexOf(ArchiveReader archive, string name) =>
        (uint)archive.Items.Single(e => e.FullName.EndsWith(name, StringComparison.Ordinal)).Index;

    #endregion
}
