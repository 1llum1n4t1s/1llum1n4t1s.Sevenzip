using Cube.Tests.Fixtures;
using NUnit.Framework;
using System;
using System.IO;
namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// Cube.Core のファイル操作 (IoEx.Touch、Io.Delete、Entity) を検証する。
/// </summary>
[TestFixture]
internal class CoreIoTest : FileFixture
{
    #region Touch

    /// <summary>既存ファイルへの Touch は、内容を変えずに更新日時だけを変える。</summary>
    [Test]
    public void TouchingAnExistingFile_KeepsTheContent()
    {
        var src  = Get($"{nameof(TouchingAnExistingFile_KeepsTheContent)}.txt");
        var time = new DateTime(2020, 1, 2, 3, 4, 5);
        File.WriteAllText(src, "content");

        IoEx.Touch(src, time);

        Assert.That(File.ReadAllText(src), Is.EqualTo("content"));
        Assert.That(File.GetLastWriteTime(src), Is.EqualTo(time));
    }

    /// <summary>存在しないパスへの Touch は、空のファイルを作る。</summary>
    [Test]
    public void TouchingAMissingFile_CreatesAnEmptyFile()
    {
        var src = Get($"{nameof(TouchingAMissingFile_CreatesAnEmptyFile)}.txt");

        IoEx.Touch(src);

        Assert.That(new FileInfo(src).Length, Is.Zero);
    }

    #endregion

    #region Delete

    /// <summary>読み取り専用の junction は、リンクだけを消し、リンク先の中身と属性を変えない。</summary>
    [Test]
    public void AReadOnlyJunction_IsDeletedWithoutTouchingTheTarget()
    {
        var name     = nameof(AReadOnlyJunction_IsDeletedWithoutTouchingTheTarget);
        var target   = Get(name, "target");
        var link     = Get(name, "link");
        var sentinel = Path.Combine(target, "sentinel.txt");
        Directory.CreateDirectory(target);
        File.WriteAllText(sentinel, "sentinel");
        ReparsePointSafetyTest.CreateJunction(link, target);
        File.SetAttributes(link, File.GetAttributes(link) | FileAttributes.ReadOnly);
        File.SetAttributes(target, File.GetAttributes(target) | FileAttributes.ReadOnly);
        var before = File.GetAttributes(target);

        try
        {
            Io.Delete(link);

            Assert.That(Directory.Exists(link), Is.False);
            Assert.That(File.GetAttributes(target), Is.EqualTo(before));
            Assert.That(File.ReadAllText(sentinel), Is.EqualTo("sentinel"));
        }
        finally
        {
            if (Directory.Exists(link))
            {
                File.SetAttributes(link, File.GetAttributes(link) & ~FileAttributes.ReadOnly);
                ReparsePointSafetyTest.DeleteJunction(link);
            }
            File.SetAttributes(target, FileAttributes.Directory);
        }
    }

    #endregion

    #region Entity

    /// <summary>末尾に区切りが付いたフォルダーでも、名前と親フォルダーは区切り無しと同じになる。</summary>
    [Test]
    public void AFolderWithATrailingSeparator_HasTheSameNames()
    {
        var src = Get(nameof(AFolderWithATrailingSeparator_HasTheSameNames), "folder.d");
        Directory.CreateDirectory(src);

        var expected = new Entity(src);
        var actual   = new Entity(src + Path.DirectorySeparatorChar);

        Assert.That(actual.Name, Is.EqualTo(expected.Name));
        Assert.That(actual.BaseName, Is.EqualTo(expected.BaseName));
        Assert.That(actual.Extension, Is.EqualTo(expected.Extension));
        Assert.That(actual.DirectoryName, Is.EqualTo(expected.DirectoryName));
    }

    #endregion
}
