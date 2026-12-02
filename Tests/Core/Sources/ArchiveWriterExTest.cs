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
/// ArchiveWriterExTest
///
/// <summary>
/// Provides additional tests for the ArchiveWriter class.
/// </summary>
///
/* ------------------------------------------------------------------------- */
[TestFixture]
internal class ArchiveWriterExTest : FileFixture
{
    #region Tests

    /* --------------------------------------------------------------------- */
    ///
    /// TestHierarchicalDirectory
    ///
    /// <summary>
    /// Tests to compress files and hierarchical directories.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void TestHierarchicalDirectory()
    {
        var expected = new[]
        {
            @"Sample.txt",
            @"Sample 00..01",
            @"Sample 00..01\Dot 2018.02.13.txt",
            @"Sample 00..01\Empty.txt",
            @"Sample 00..01\FileInDirectory.txt",
            @"Sample 00..01\Filter.txt",
            @"Sample 00..01\FilterDirectory",
            @"Sample 00..01\FilterDirectory\Filter.txt",
            @"Sample 00..01\FilterDirectory\Sample.txt",
        };

        var file = Get($"{nameof(TestHierarchicalDirectory)}.zip");
        using (var obj = new ArchiveWriter(Format.Zip, new()))
        {
            obj.Add(GetSource("Sample.txt"));
            obj.Add(GetSource("Sample 00..01"));
            obj.Save(file);
        }

        using var dest = new ArchiveReader(file);
        Assert.That(dest.Items.Select(e => e.FullName), Is.EqualTo(expected));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// WithCjk
    ///
    /// <summary>
    /// Tests to compress a file containing a CJK filename.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [TestCase(CodePage.Utf8)]
    [TestCase(CodePage.Japanese)]
    public void WithCjk(CodePage cp)
    {
        var zip  = Format.Zip;
        var src  = Get("日本語のファイル名.txt");
        var dest = Get($"{nameof(WithCjk)}{zip}{cp}.zip");

        Io.Copy(GetSource("Sample.txt"), src, true);
        Assert.That(Io.Exists(src), Is.True);

        using (var obj = new ArchiveWriter(zip, new() { CodePage = cp }))
        {
            obj.Add(src);
            obj.Save(dest);
        }

        // 非 ASCII 名は読み取り側にも同じ CodePage を明示する (CI は ja-JP ではない)
        using var reader = new ArchiveReader(dest, new ArchiveOption { CodePage = cp });
        Assert.That(reader.Items.Select(e => $"{e.FullName}:{e.Length}"),
            Is.EqualTo(new[] { "日本語のファイル名.txt:13" }));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// WithFilter
    ///
    /// <summary>
    /// Tests to create an archive with filter values.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [TestCase(true, new[]
    {
        "Sample.txt",
        "Sample 00..01",
        @"Sample 00..01\Dot 2018.02.13.txt",
        @"Sample 00..01\Empty.txt",
        @"Sample 00..01\FileInDirectory.txt",
    })]
    [TestCase(false, new[]
    {
        "Sample.txt",
        "Sample 00..01",
        @"Sample 00..01\Dot 2018.02.13.txt",
        @"Sample 00..01\Empty.txt",
        @"Sample 00..01\FileInDirectory.txt",
        @"Sample 00..01\Filter.txt",
        @"Sample 00..01\FilterDirectory",
        @"Sample 00..01\FilterDirectory\Filter.txt",
        @"Sample 00..01\FilterDirectory\Sample.txt",
    })]
    public void WithFilter(bool enabled, string[] expected)
    {
        var dest = Get($"Filter{enabled}.zip");
        var opts = new CompressionOption
        {
            Filter = enabled ?
                     Filter.From(new[] { "Filter.txt", "FilterDirectory" }) :
                     null,
        };

        using (var obj = new ArchiveWriter(Format.Zip, opts))
        {
            obj.Add(GetSource("Sample.txt"));
            obj.Add(GetSource("Sample 00..01"));
            obj.Save(dest);
        }

        using var reader = new ArchiveReader(dest);
        Assert.That(reader.Items.Select(e => e.FullName), Is.EqualTo(expected));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Add_NotFound
    ///
    /// <summary>
    /// Tests the Add method with an inexistent file.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Add_NotFound() => Assert.That(() =>
    {
        using var obj = new ArchiveWriter(Format.Zip);
        obj.Add(GetSource("NotFound.txt"));
    }, Throws.TypeOf<FileNotFoundException>());

    /* --------------------------------------------------------------------- */
    ///
    /// Add_FileShareNone_ThrowsAccessException
    ///
    /// <summary>
    /// 既定 (<see cref="CompressionOption.SkipInaccessibleFiles"/> = false) では、
    /// <see cref="FileShare.None"/> で他プロセスが排他保持しているファイルを Add すると
    /// <see cref="AccessException"/> が投げられる (後方互換挙動)。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Add_FileShareNone_ThrowsAccessException()
    {
        var locked = Get("locked_default.bin");
        File.WriteAllText(locked, "exclusive");
        using var hold = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.That(() =>
        {
            using var obj = new ArchiveWriter(Format.Zip);
            obj.Add(locked);
        }, Throws.TypeOf<AccessException>());
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Add_SkipInaccessibleFiles_SkipsAndFiresEvent
    ///
    /// <summary>
    /// <see cref="CompressionOption.SkipInaccessibleFiles"/> = true のとき、
    /// <see cref="FileShare.None"/> で排他保持されたファイルは例外を投げずにスキップされ、
    /// <see cref="ArchiveWriter.FileSkipped"/> イベントが発火する。読めるファイルだけが
    /// アーカイブに収まる。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Add_SkipInaccessibleFiles_SkipsAndFiresEvent()
    {
        var readable = Get("readable.txt");
        var locked   = Get("locked_skip.bin");
        var dest     = Get($"{nameof(Add_SkipInaccessibleFiles_SkipsAndFiresEvent)}.zip");
        File.WriteAllText(readable, "ok");
        File.WriteAllText(locked, "exclusive");

        using var hold = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var skipped = new List<FileSkippedEventArgs>();
        using (var obj = new ArchiveWriter(Format.Zip, new() { SkipInaccessibleFiles = true }))
        {
            obj.FileSkipped += (_, e) => skipped.Add(e);

            Assert.That(() => obj.Add(readable), Throws.Nothing);
            Assert.That(() => obj.Add(locked),   Throws.Nothing);
            obj.Save(dest);
        }

        Assert.That(skipped, Has.Count.EqualTo(1));
        Assert.That(skipped[0].FullName,     Is.EqualTo(locked));
        Assert.That(skipped[0].RelativeName, Is.EqualTo("locked_skip.bin"));
        Assert.That(skipped[0].Reason,       Is.Not.Null);

        using var reader = new ArchiveReader(dest);
        Assert.That(reader.Items, Has.Count.EqualTo(1));
        Assert.That(reader.Items[0].FullName, Is.EqualTo("readable.txt"));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Add_WithAName_StoresTheEntryUnderTheName
    ///
    /// <summary>
    /// Add(src, name) が、指定した名前でエントリを格納することを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Add_WithAName_StoresTheEntryUnderTheName()
    {
        var dest = Create(nameof(Add_WithAName_StoresTheEntryUnderTheName), "renamed.txt");

        Assert.That(Entries(dest), Is.EqualTo(new[] { "renamed.txt:13" }));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Add_WithAParentDirectoryName_StoresTheEntryWithoutTheParent
    ///
    /// <summary>
    /// 親ディレクトリ (..) を含む名前が、サニタイズされて書庫の外を指さない
    /// ことを確認する (Zip Slip の生成側対策)。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Add_WithAParentDirectoryName_StoresTheEntryWithoutTheParent()
    {
        var dest = Create(nameof(Add_WithAParentDirectoryName_StoresTheEntryWithoutTheParent), @"..\..\evil.txt");

        Assert.That(Entries(dest), Is.EqualTo(new[] { "evil.txt:13" }));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Add_WithAnEmptyNameAfterSanitizing_ThrowsArgumentException
    ///
    /// <summary>
    /// サニタイズ後に空になる名前が、ArgumentException (name) で拒否されることを
    /// 確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Add_WithAnEmptyNameAfterSanitizing_ThrowsArgumentException()
    {
        using var obj = new ArchiveWriter(Format.Zip);

        Assert.That(() => obj.Add(GetSource("Sample.txt"), ".."),
            Throws.TypeOf<ArgumentException>().With.Property(nameof(ArgumentException.ParamName)).EqualTo("name"));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Add_WithANullName_ThrowsArgumentNullException
    ///
    /// <summary>
    /// null の名前が ArgumentNullException (name) で拒否されることを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Add_WithANullName_ThrowsArgumentNullException()
    {
        using var obj = new ArchiveWriter(Format.Zip);

        Assert.That(() => obj.Add(GetSource("Sample.txt"), null),
            Throws.TypeOf<ArgumentNullException>().With.Property(nameof(ArgumentNullException.ParamName)).EqualTo("name"));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Add_AStreamWithAnEmptyName_ThrowsArgumentException
    ///
    /// <summary>
    /// 空の名前の Stream 追加が ArgumentException (name) で拒否されることを
    /// 確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Add_AStreamWithAnEmptyName_ThrowsArgumentException()
    {
        using var obj = new ArchiveWriter(Format.Zip);
        using var src = new MemoryStream([1, 2, 3]);

        Assert.That(() => obj.Add(src, string.Empty),
            Throws.TypeOf<ArgumentException>().With.Property(nameof(ArgumentException.ParamName)).EqualTo("name"));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Add_ANullStream_ThrowsArgumentNullException
    ///
    /// <summary>
    /// null の Stream 追加が ArgumentNullException (src) で拒否されることを
    /// 確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Add_ANullStream_ThrowsArgumentNullException()
    {
        using var obj = new ArchiveWriter(Format.Zip);

        Assert.That(() => obj.Add((Stream)null, "a.txt"),
            Throws.TypeOf<ArgumentNullException>().With.Property(nameof(ArgumentNullException.ParamName)).EqualTo("src"));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Add_AfterDispose_ThrowsObjectDisposedException
    ///
    /// <summary>
    /// 破棄済みの ArchiveWriter への Add が ObjectDisposedException になる
    /// ことを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Add_AfterDispose_ThrowsObjectDisposedException()
    {
        var obj = new ArchiveWriter(Format.Zip);
        obj.Dispose();

        Assert.That(() => obj.Add(GetSource("Sample.txt")), Throws.TypeOf<ObjectDisposedException>());
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Save_AfterDispose_ThrowsObjectDisposedException
    ///
    /// <summary>
    /// 破棄済みの ArchiveWriter への Save が ObjectDisposedException になる
    /// ことを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Save_AfterDispose_ThrowsObjectDisposedException()
    {
        var obj = new ArchiveWriter(Format.Zip);
        obj.Dispose();

        Assert.That(() => obj.Save(Get($"{nameof(Save_AfterDispose_ThrowsObjectDisposedException)}.zip")),
            Throws.TypeOf<ObjectDisposedException>());
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Dispose_Twice_DoesNotThrow
    ///
    /// <summary>
    /// Dispose を 2 回呼んでも例外にならないことを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Dispose_Twice_DoesNotThrow()
    {
        var obj = new ArchiveWriter(Format.Zip);
        obj.Dispose();

        Assert.That(obj.Dispose, Throws.Nothing);
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Dispose_AfterAddingAStream_RemovesTheTemporaryDirectory
    ///
    /// <summary>
    /// Add(Stream) が作成した一時ディレクトリが、Dispose で削除されることを
    /// 確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Dispose_AfterAddingAStream_RemovesTheTemporaryDirectory()
    {
        var before = Directory.GetDirectories(Path.GetTempPath(), "SevenZipStream_*");
        var obj    = new ArchiveWriter(Format.Zip);
        obj.Add(new MemoryStream([1, 2, 3]), "a.bin");
        var created = Directory.GetDirectories(Path.GetTempPath(), "SevenZipStream_*").Except(before).ToList();
        Assume.That(created, Has.Count.EqualTo(1));

        obj.Dispose();

        Assert.That(Directory.Exists(created[0]), Is.False);
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Add_AFilterThatThrowsOnAChild_LeavesNoPartialTree
    ///
    /// <summary>
    /// ディレクトリの再帰追加の途中でフィルターが例外を投げたとき、そこまでに
    /// 積んだエントリが巻き戻され、以前に追加済みのエントリだけが書庫へ入る
    /// ことを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Add_AFilterThatThrowsOnAChild_LeavesNoPartialTree()
    {
        var dest = Get($"{nameof(Add_AFilterThatThrowsOnAChild_LeavesNoPartialTree)}.zip");
        var opts = new CompressionOption
        {
            Filter = e => e.Name == "Filter.txt" ? throw new InvalidOperationException("filter") : false,
        };

        using (var obj = new ArchiveWriter(Format.Zip, opts))
        {
            obj.Add(GetSource("Sample.txt"));
            Assert.That(() => obj.Add(GetSource("Sample 00..01")), Throws.TypeOf<InvalidOperationException>());
            obj.Save(dest);
        }

        Assert.That(Entries(dest), Is.EqualTo(new[] { "Sample.txt:13" }));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Save_WithoutEmptyDirectories_KeepsOnlyDirectoriesWithFiles
    ///
    /// <summary>
    /// IncludeEmptyDirectories = false のとき、子孫にファイルを持たない
    /// ディレクトリ (空のディレクトリだけを含むディレクトリを含む) が除外され、
    /// ファイルへ至る祖先ディレクトリが残ることを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Save_WithoutEmptyDirectories_KeepsOnlyDirectoriesWithFiles()
    {
        var root = Get(nameof(Save_WithoutEmptyDirectories_KeepsOnlyDirectoriesWithFiles), "root");
        Io.CreateDirectory(Io.Combine(root, "empty"));
        Io.CreateDirectory(Io.Combine(root, "onlyempty", "inner"));
        Io.CreateDirectory(Io.Combine(root, "keep", "deep"));
        File.WriteAllText(Io.Combine(root, "keep", "deep", "f.txt"), "hello");

        var dest = Get(nameof(Save_WithoutEmptyDirectories_KeepsOnlyDirectoriesWithFiles), "dest.zip");
        using (var obj = new ArchiveWriter(Format.Zip, new() { IncludeEmptyDirectories = false }))
        {
            obj.Add(root, "root");
            obj.Save(dest);
        }

        Assert.That(Entries(dest), Is.EqualTo(new[]
        {
            "root (dir)",
            @"root\keep (dir)",
            @"root\keep\deep (dir)",
            @"root\keep\deep\f.txt:5",
        }));
    }

    #endregion

    #region Implementations

    /* --------------------------------------------------------------------- */
    ///
    /// Create
    ///
    /// <summary>
    /// Sample.txt を指定した名前で追加した ZIP を作成する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private string Create(string prefix, string name)
    {
        var dest = Get($"{prefix}.zip");
        using var obj = new ArchiveWriter(Format.Zip);
        obj.Add(GetSource("Sample.txt"), name);
        obj.Save(dest);
        return dest;
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Entries
    ///
    /// <summary>
    /// 書庫のエントリを「名前:サイズ」(ディレクトリは「名前 (dir)」) の一覧にする。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private static IList<string> Entries(string src)
    {
        using var reader = new ArchiveReader(src);
        return reader.Items.Select(e => e.IsDirectory ? $"{e.FullName} (dir)" : $"{e.FullName}:{e.Length}").ToList();
    }

    #endregion
}
