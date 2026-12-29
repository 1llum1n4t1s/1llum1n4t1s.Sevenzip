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
using System.Diagnostics;
using System.IO;
using System.Linq;
namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// 再解析ポイント (ディレクトリ junction・シンボリックリンク) を含むファイルシステム操作の
/// 安全性を検証する。各テストは、リンク先 (outside) の sentinel.txt が無傷のままであることを確かめる。
/// </summary>
[TestFixture]
internal class ReparsePointSafetyTest : FileFixture
{
    #region Writer

    /// <summary>追加元の中のディレクトリ junction は、Add が AccessException で拒否する。</summary>
    [Test]
    public void AJunctionInTheSource_IsRejectedByAdd()
    {
        var (src, outside, link) = Layout(nameof(AJunctionInTheSource_IsRejectedByAdd));

        try
        {
            using var writer = new ArchiveWriter(Format.Zip);

            Assert.Throws<AccessException>(() => writer.Add(src));
            Assert.That(Sentinel(outside), Is.EqualTo("sentinel"));
        }
        finally { DeleteJunction(link); }
    }

    /// <summary>SkipInaccessibleFiles が有効なら、追加元の中の junction を通知してスキップする。</summary>
    [Test]
    public void AJunctionInTheSource_IsReportedAndSkippedWhenSkippingIsEnabled()
    {
        var name = nameof(AJunctionInTheSource_IsReportedAndSkippedWhenSkippingIsEnabled);
        var (src, _, link) = Layout(name);
        var dest    = Get(name, "out.zip");
        var skipped = new List<FileSkippedEventArgs>();

        try
        {
            using (var writer = new ArchiveWriter(Format.Zip, new CompressionOption { SkipInaccessibleFiles = true }))
            {
                writer.FileSkipped += (_, e) => skipped.Add(e);
                writer.Add(src);
                writer.Save(dest);
            }

            Assert.That(skipped.Select(e => e.FullName), Is.EqualTo(new[] { link }));
        }
        finally { DeleteJunction(link); }
    }

    /// <summary>スキップした junction の先のファイルは、書庫に入らない。</summary>
    [Test]
    public void ASkippedJunction_DoesNotPutItsTargetIntoTheArchive()
    {
        var name = nameof(ASkippedJunction_DoesNotPutItsTargetIntoTheArchive);
        var (src, _, link) = Layout(name);
        var dest = Get(name, "out.zip");

        try
        {
            using (var writer = new ArchiveWriter(Format.Zip, new CompressionOption { SkipInaccessibleFiles = true }))
            {
                writer.Add(src);
                writer.Save(dest);
            }

            using var reader = new ArchiveReader(dest);
            Assert.That(reader.Items.Select(e => e.FullName), Has.None.EndsWith(@"junction\sentinel.txt"));
        }
        finally { DeleteJunction(link); }
    }

    #endregion

    #region Io

    /// <summary>junction を含むディレクトリの再帰削除は、junction だけを消し、リンク先を消さない。</summary>
    [Test]
    public void ADirectoryWithAJunction_IsDeletedWithoutTouchingTheTarget()
    {
        var (src, outside, _) = Layout(nameof(ADirectoryWithAJunction_IsDeletedWithoutTouchingTheTarget));

        Io.Delete(src);

        Assert.That(Directory.Exists(src), Is.False);
        Assert.That(Sentinel(outside), Is.EqualTo("sentinel"));
    }

    /// <summary>junction を含むディレクトリの再帰コピーは、IOException で拒否する。</summary>
    [Test]
    public void ADirectoryWithAJunction_IsRejectedByCopy()
    {
        var name = nameof(ADirectoryWithAJunction_IsRejectedByCopy);
        var (src, outside, link) = Layout(name);

        try
        {
            Assert.Throws<IOException>(() => Io.Copy(src, Get(name, "dest"), false));
            Assert.That(Sentinel(outside), Is.EqualTo("sentinel"));
        }
        finally { DeleteJunction(link); }
    }

    /// <summary>junction を含むディレクトリの再帰移動は、IOException で拒否する。</summary>
    [Test]
    public void ADirectoryWithAJunction_IsRejectedByMove()
    {
        var name = nameof(ADirectoryWithAJunction_IsRejectedByMove);
        var (src, outside, link) = Layout(name);

        try
        {
            Assert.Throws<IOException>(() => Io.Move(src, Get(name, "dest"), false));
            Assert.That(Sentinel(outside), Is.EqualTo("sentinel"));
        }
        finally { DeleteJunction(link); }
    }

    #endregion

    #region Extraction

    /// <summary>
    /// 展開先に、書庫のフォルダー名と同じ junction があると、展開は SevenZipException (内包は IOException) で失敗し、
    /// junction の先には何も書き出さない。
    /// </summary>
    [Test]
    public void AJunctionInTheDestination_IsRejectedByExtraction()
    {
        var name    = nameof(AJunctionInTheDestination_IsRejectedByExtraction);
        var dest    = Get(name, "dest");
        var outside = Get(name, "outside");
        Directory.CreateDirectory(dest);
        Directory.CreateDirectory(outside);
        var link = Path.Combine(dest, "Sample");
        CreateJunction(link, outside);

        try
        {
            using var reader = new ArchiveReader(GetSource("Sample.zip"));

            var error = Assert.Throws<SevenZipException>(() => reader.Save(dest));
            Assert.That(error.InnerException, Is.TypeOf<IOException>());
            Assert.That(Directory.EnumerateFileSystemEntries(outside), Is.Empty);
        }
        finally { DeleteJunction(link); }
    }

    /// <summary>
    /// 展開先に、書庫のファイル名と同じシンボリックリンクがあると、展開は SevenZipException (内包は IOException) で失敗する。
    /// </summary>
    /// <remarks>
    /// ファイルの再解析ポイントは、シンボリックリンクでしか作れない。作成には特権
    /// (管理者、または Windows の開発者モード) が要るため、権限が無い環境では前提不成立として中断する。
    /// </remarks>
    [Test]
    public void ASymbolicLinkInTheDestination_IsRejectedByExtraction()
    {
        var name    = nameof(ASymbolicLinkInTheDestination_IsRejectedByExtraction);
        var folder  = Path.Combine(Get(name, "dest"), "Sample");
        var target  = Path.Combine(Get(name, "outside"), "target.txt");
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        File.WriteAllText(target, "target");
        var link = Path.Combine(folder, "Bar.txt");
        try { File.CreateSymbolicLink(link, target); }
        catch (IOException e)
        {
            Assume.That(false, $"シンボリックリンクを作成する特権 (管理者または開発者モード) が無い: {e.Message}");
        }
        using var reader = new ArchiveReader(GetSource("Sample.zip"));

        var error = Assert.Throws<SevenZipException>(() => reader.Save(Get(name, "dest")));

        Assert.That(error.InnerException, Is.TypeOf<IOException>());
        Assert.That(File.ReadAllText(target), Is.EqualTo("target"));
    }

    /// <summary>OpenDirectory のハンドルを保持している間は、そのディレクトリを改名できない。</summary>
    [Test]
    public void ALockedDirectory_CannotBeRenamed()
    {
        var name = nameof(ALockedDirectory_CannotBeRenamed);
        var folder = Get(name, "locked");
        Directory.CreateDirectory(folder);

        using var handle = FileSystemHelper.OpenDirectory(folder);

        Assert.Throws<IOException>(() => Directory.Move(folder, Get(name, "moved")));
    }

    /// <summary>OpenDirectory のハンドルを保持している間は、そのディレクトリを削除できない。</summary>
    [Test]
    public void ALockedDirectory_CannotBeDeleted()
    {
        var folder = Get(nameof(ALockedDirectory_CannotBeDeleted), "locked");
        Directory.CreateDirectory(folder);

        using var handle = FileSystemHelper.OpenDirectory(folder);

        Assert.Throws<IOException>(() => Directory.Delete(folder));
    }

    /// <summary>属性設定の処理中は、対象のファイルを改名できない。</summary>
    [Test]
    public void AnAttributeTarget_CannotBeRenamedWhileApplying()
    {
        var name = nameof(AnAttributeTarget_CannotBeRenamedWhileApplying);
        var root = Get(name, "root");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "a.txt"), "a");

        FileSystemHelper.ApplyExtractionAttributes(root, "a.txt",
            path => Assert.Throws<IOException>(() => File.Move(path, path + ".moved")));
    }

    /// <summary>読み取りが拒否されている対象でも、属性設定は失敗しない。</summary>
    [Test]
    public void AnUnreadableAttributeTarget_IsStillProcessed()
    {
        var name = nameof(AnUnreadableAttributeTarget_IsStillProcessed);
        var root = Get(name, "root");
        Directory.CreateDirectory(root);
        var file = new FileInfo(Path.Combine(root, "a.txt"));
        File.WriteAllText(file.FullName, "a");
        var rule = new System.Security.AccessControl.FileSystemAccessRule(
            System.Security.Principal.WindowsIdentity.GetCurrent().User,
            System.Security.AccessControl.FileSystemRights.ReadData,
            System.Security.AccessControl.AccessControlType.Deny);
        var security = file.GetAccessControl();
        security.AddAccessRule(rule);
        file.SetAccessControl(security);
        var called = false;

        try { FileSystemHelper.ApplyExtractionAttributes(root, "a.txt", _ => called = true); }
        finally
        {
            security.RemoveAccessRule(rule);
            file.SetAccessControl(security);
        }

        Assert.That(called, Is.True);
    }

    /// <summary>他で排他的に開かれている対象でも、属性設定は失敗しない。</summary>
    [Test]
    public void AnAttributeTargetOpenedExclusively_IsStillProcessed()
    {
        var name = nameof(AnAttributeTargetOpenedExclusively_IsStillProcessed);
        var root = Get(name, "root");
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "a.txt");
        File.WriteAllText(file, "a");
        var called = false;

        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            FileSystemHelper.ApplyExtractionAttributes(root, "a.txt", _ => called = true);

        Assert.That(called, Is.True);
    }

    #endregion

    #region Helpers

    /// <summary>
    /// src (中に outside を指す junction を持つ) と outside (sentinel.txt を持つ) を作る。
    /// </summary>
    private (string Src, string Outside, string Link) Layout(string name)
    {
        var src     = Get(name, "src");
        var outside = Get(name, "outside");
        Directory.CreateDirectory(src);
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "sentinel.txt"), "sentinel");
        var link = Path.Combine(src, "junction");
        CreateJunction(link, outside);
        return (src, outside, link);
    }

    /// <summary>outside の sentinel.txt の内容を返す。</summary>
    private static string Sentinel(string outside) => File.ReadAllText(Path.Combine(outside, "sentinel.txt"));

    /// <summary>ディレクトリ junction を作成する (mklink /J)。</summary>
    internal static void CreateJunction(string link, string target)
    {
        var info = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute         = false,
            RedirectStandardError  = true,
            RedirectStandardOutput = true,
        };
        info.ArgumentList.Add("/d");
        info.ArgumentList.Add("/c");
        info.ArgumentList.Add("mklink");
        info.ArgumentList.Add("/J");
        info.ArgumentList.Add(link);
        info.ArgumentList.Add(target);

        using var process = Process.Start(info) ?? throw new InvalidOperationException("Failed to start mklink.");
        process.WaitForExit();
        if (process.ExitCode != 0) throw new IOException(process.StandardError.ReadToEnd());
    }

    /// <summary>junction 自体だけを削除する (リンク先の内容は消さない)。</summary>
    internal static void DeleteJunction(string path)
    {
        if (Directory.Exists(path) &&
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            Directory.Delete(path, false);
        }
    }

    #endregion
}
