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
using System.Collections.Generic;
using System.IO;
using System.Linq;
namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// Io.Move の衝突時の動作を検証する。
/// Io.Move と、その下の MoveOne / MoveRecursive / MoveOrCopy は cccc 基準以下
/// (max 5 以下) の関数であり、ここの既存の検証は規則に合わせて整えるだけにとどめる。
/// </summary>
[TestFixture]
internal class IoMoveTest : FileFixture
{
    [TearDown]
    public void RestoreIo() => Io.Configure(new());

    #region Without overwrite

    /// <summary>上書きなしで宛先が既にあるファイルの移動は、IOException で拒否される。</summary>
    [Test]
    public void AFileWhoseDestinationExists_IsRejectedWithoutOverwrite()
    {
        var (src, dest) = CreateFiles(nameof(AFileWhoseDestinationExists_IsRejectedWithoutOverwrite));

        var ex = Assert.Throws<IOException>(() => Io.Move(src, dest, false));

        Assert.That(ex.Message, Is.EqualTo($"The destination path already exists: {dest}"));
    }

    /// <summary>上書きなしで拒否されたファイルの移動は、移動元の内容を変えない。</summary>
    [Test]
    public void ARejectedFileMove_KeepsTheSourceContent()
    {
        var (src, dest) = CreateFiles(nameof(ARejectedFileMove_KeepsTheSourceContent));
        Assert.Throws<IOException>(() => Io.Move(src, dest, false));

        Assert.That(File.ReadAllText(src), Is.EqualTo("source"));
    }

    /// <summary>上書きなしで拒否されたファイルの移動は、宛先の内容を変えない。</summary>
    [Test]
    public void ARejectedFileMove_KeepsTheDestinationContent()
    {
        var (src, dest) = CreateFiles(nameof(ARejectedFileMove_KeepsTheDestinationContent));
        Assert.Throws<IOException>(() => Io.Move(src, dest, false));

        Assert.That(File.ReadAllText(dest), Is.EqualTo("destination"));
    }

    /// <summary>上書きなしで宛先に同名ファイルがあるフォルダーの移動は、IOException で拒否される。</summary>
    [Test]
    public void AFolderWithACollidingFile_IsRejectedWithoutOverwrite()
    {
        var (src, dest) = CreateFolders(nameof(AFolderWithACollidingFile_IsRejectedWithoutOverwrite));

        var ex = Assert.Throws<IOException>(() => Io.Move(src, dest, false));

        Assert.That(ex.Message, Is.EqualTo(
            $"The destination path already exists: {Path.Combine(dest, "collision.txt")}"));
    }

    /// <summary>拒否されたフォルダーの移動は、移動元のファイルの内容を変えない。</summary>
    [Test]
    public void ARejectedFolderMove_KeepsTheSourceContent()
    {
        var (src, dest) = CreateFolders(nameof(ARejectedFolderMove_KeepsTheSourceContent));
        Assert.Throws<IOException>(() => Io.Move(src, dest, false));

        Assert.That(File.ReadAllText(Path.Combine(src, "collision.txt")), Is.EqualTo("source"));
    }

    /// <summary>拒否されたフォルダーの移動は、宛先のファイルの内容を変えない。</summary>
    [Test]
    public void ARejectedFolderMove_KeepsTheDestinationContent()
    {
        var (src, dest) = CreateFolders(nameof(ARejectedFolderMove_KeepsTheDestinationContent));
        Assert.Throws<IOException>(() => Io.Move(src, dest, false));

        Assert.That(File.ReadAllText(Path.Combine(dest, "collision.txt")), Is.EqualTo("destination"));
    }

    #endregion

    #region With overwrite

    /// <summary>上書きありの移動は、宛先の内容を移動元の内容へ置き換える。</summary>
    [Test]
    public void AFileMovedWithOverwrite_ReplacesTheDestinationContent()
    {
        var (src, dest) = CreateFiles(nameof(AFileMovedWithOverwrite_ReplacesTheDestinationContent));

        Io.Move(src, dest, true);

        Assert.That(File.ReadAllText(dest), Is.EqualTo("source"));
    }

    /// <summary>上書きありの移動は、移動元を残さず、退避ファイルも残さない。</summary>
    [Test]
    public void AFileMovedWithOverwrite_LeavesOnlyTheDestination()
    {
        var (src, dest) = CreateFiles(nameof(AFileMovedWithOverwrite_LeavesOnlyTheDestination));

        Io.Move(src, dest, true);

        Assert.That(Directory.GetFiles(Path.GetDirectoryName(dest)), Is.EqualTo(new[] { dest }));
    }

    /// <summary>上書きありの移動は、既存の宛先を宛先と同じボリュームへ退避してから、移動元を移す。</summary>
    [Test]
    public void AFileMovedWithOverwrite_BacksUpTheDestinationBeforeMovingTheSource()
    {
        var (src, dest) = CreateFiles(nameof(AFileMovedWithOverwrite_BacksUpTheDestinationBeforeMovingTheSource));
        var controller = new RecordingIoController();
        Io.Configure(controller);

        Io.Move(src, dest, true);

        Assert.That(controller.Moves.Select(e => Path.GetFullPath(e.Source)), Is.EqualTo(new[]
        {
            Path.GetFullPath(dest),
            Path.GetFullPath(src),
        }));
    }

    /// <summary>退避先は、宛先と同じフォルダーの「.宛先名.GUID.bak」になる。</summary>
    [Test]
    public void TheBackupOfTheDestination_IsADotFileNextToTheDestination()
    {
        var (src, dest) = CreateFiles(nameof(TheBackupOfTheDestination_IsADotFileNextToTheDestination));
        var controller = new RecordingIoController();
        Io.Configure(controller);

        Io.Move(src, dest, true);

        var directory = Path.GetDirectoryName(Path.GetFullPath(dest));
        Assert.That(
            Path.GetFullPath(controller.Moves[0].Destination),
            Does.Match("^" + System.Text.RegularExpressions.Regex.Escape(
                Path.Combine(directory, ".dest.txt.")) + "[0-9a-f]{32}\\.bak$"));
    }

    /// <summary>移動後の宛先の時刻再設定に失敗しても、元の例外が伝わる。</summary>
    [Test]
    public void AFailureToResetTheDestinationTimes_PropagatesTheOriginalException()
    {
        var (src, dest) = CreateFiles(nameof(AFailureToResetTheDestinationTimes_PropagatesTheOriginalException));
        Io.Configure(new TimeFailureController(dest));

        var ex = Assert.Throws<IOException>(() => Io.Move(src, dest, true));

        Assert.That(ex.Message, Is.EqualTo("time failed"));
    }

    /// <summary>移動後の宛先の時刻再設定に失敗しても、宛先は移動元の内容のままで、退避ファイルを残さない。</summary>
    [Test]
    public void AFailureToResetTheDestinationTimes_LeavesOnlyTheNewDestination()
    {
        var (src, dest) = CreateFiles(nameof(AFailureToResetTheDestinationTimes_LeavesOnlyTheNewDestination));
        Io.Configure(new TimeFailureController(dest));
        Assert.Throws<IOException>(() => Io.Move(src, dest, true));

        Assert.That(Directory.GetFiles(Path.GetDirectoryName(dest)), Is.EqualTo(new[] { dest }));
        Assert.That(File.ReadAllText(dest), Is.EqualTo("source"));
    }

    /// <summary>宛先の退避後の時刻再設定に失敗しても、宛先は元の内容へ戻り、元の例外が伝わる。</summary>
    [Test]
    public void AFailureAfterSettingTheDestinationAside_RestoresTheDestination()
    {
        var (src, dest) = CreateFiles(nameof(AFailureAfterSettingTheDestinationAside_RestoresTheDestination));
        Io.Configure(new BackupTimeFailureController());

        var ex = Assert.Throws<IOException>(() => Io.Move(src, dest, true));

        Assert.That(ex.Message, Is.EqualTo("backup time failed"));
        Assert.That(File.ReadAllText(dest), Is.EqualTo("destination"));
        Assert.That(File.ReadAllText(src), Is.EqualTo("source"));
        Assert.That(Directory.GetFiles(Path.GetDirectoryName(dest)).OrderBy(e => e),
            Is.EqualTo(new[] { dest, src }.OrderBy(e => e)));
    }

    /// <summary>付加後に 255 文字を超える宛先名でも上書きでき、退避名は 255 文字以内になる。</summary>
    [TestCase("")]
    [TestCase("\U0001F600")]
    public void ALongDestinationName_IsReplacedWithATruncatedBackupName(string middle)
    {
        var root = Get(nameof(ALongDestinationName_IsReplacedWithATruncatedBackupName), $"{middle.Length}");
        var src  = Path.Combine(root, "src.txt");
        var dest = Path.Combine(root, new string('a', 216) + middle + ".txt");
        Directory.CreateDirectory(root);
        File.WriteAllText(src, "source");
        File.WriteAllText(dest, "destination");
        var controller = new RecordingIoController();
        Io.Configure(controller);

        Io.Move(src, dest, true);

        var backup = Path.GetFileName(controller.Moves[0].Destination);
        Assert.That(File.ReadAllText(dest), Is.EqualTo("source"));
        Assert.That(backup.Length, Is.LessThanOrEqualTo(255));
        Assert.That(backup.Where((c, i) => char.IsHighSurrogate(c) && !char.IsLowSurrogate(backup[i + 1])), Is.Empty);
    }

    #endregion

    #region Folder destinations

    /// <summary>移動元そのもの、またはその配下へのフォルダー移動は、何も変えずに拒否する。</summary>
    [TestCase("src")]
    [TestCase("SRC\\")]
    [TestCase("src\\.")]
    public void AFolderMovedOntoItself_IsRejected(string relative)
    {
        var root = Get(nameof(AFolderMovedOntoItself_IsRejected), $"{relative.Length}");
        var src  = Path.Combine(root, "src");
        Directory.CreateDirectory(src);

        Assert.Throws<IOException>(() => Io.Move(src, Path.Combine(root, relative), false));

        Assert.That(Directory.Exists(src), Is.True);
    }

    /// <summary>移動元の配下へのフォルダーの移動とコピーは、宛先を作らずに拒否する。</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void AFolderTransferredIntoItself_IsRejected(bool move)
    {
        var root = Get(nameof(AFolderTransferredIntoItself_IsRejected), $"{move}");
        var src  = Path.Combine(root, "src");
        var dest = Path.Combine(src, new string('d', 200));
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "file.txt"), "source");

        Assert.Throws<IOException>(() => Transfer(move, src, dest));

        Assert.That(Directory.GetDirectories(src), Is.Empty);
        Assert.That(File.ReadAllText(Path.Combine(src, "file.txt")), Is.EqualTo("source"));
    }

    /// <summary>既存ファイルを宛先にしたフォルダーの移動とコピーは、両方を残して拒否する。</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void AFolderTransferredOntoAFile_IsRejected(bool move)
    {
        var root = Get(nameof(AFolderTransferredOntoAFile_IsRejected), $"{move}");
        var src  = Path.Combine(root, "src");
        var dest = Path.Combine(root, "dest.txt");
        Directory.CreateDirectory(src);
        File.WriteAllText(dest, "destination");

        Assert.Throws<IOException>(() => Transfer(move, src, dest));

        Assert.That(Directory.Exists(src), Is.True);
        Assert.That(File.ReadAllText(dest), Is.EqualTo("destination"));
    }

    /// <summary>移動元のサブフォルダーと同名のファイルが宛先にあれば、そのサブフォルダーを消さずに拒否する。</summary>
    [Test]
    public void ASubfolderCollidingWithAFile_IsKept()
    {
        var root = Get(nameof(ASubfolderCollidingWithAFile_IsKept));
        var sub  = Path.Combine(root, "src", "sub");
        var file = Path.Combine(root, "dest", "sub");
        Directory.CreateDirectory(sub);
        Directory.CreateDirectory(Path.Combine(root, "dest"));
        File.WriteAllText(file, "destination");

        Assert.Throws<IOException>(() => Io.Move(Path.Combine(root, "src"), Path.Combine(root, "dest"), true));

        Assert.That(Directory.Exists(sub), Is.True);
        Assert.That(File.ReadAllText(file), Is.EqualTo("destination"));
    }

    /// <summary>名前が移動元で始まるだけの兄弟フォルダーへは移動できる。</summary>
    [Test]
    public void AFolderMovedToASiblingWithTheSamePrefix_IsMoved()
    {
        var root = Get(nameof(AFolderMovedToASiblingWithTheSamePrefix_IsMoved));
        var src  = Path.Combine(root, "dir");
        var dest = Path.Combine(root, "dir2");
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "file.txt"), "source");

        Io.Move(src, dest, false);

        Assert.That(File.ReadAllText(Path.Combine(dest, "file.txt")), Is.EqualTo("source"));
        Assert.That(Directory.Exists(src), Is.False);
    }

    /// <summary>移動中に移動元へ追加されたファイルは、削除せずに例外にする。</summary>
    [Test]
    public void AFileAddedToTheSourceDuringAMove_IsKept()
    {
        var root = Get(nameof(AFileAddedToTheSourceDuringAMove_IsKept));
        var src  = Path.Combine(root, "src");
        var late = Path.Combine(src, "late.txt");
        Directory.CreateDirectory(src);
        File.SetAttributes(src, FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.ReadOnly);
        var before = File.GetAttributes(src);
        Io.Configure(new LateFileController(late));

        Assert.Throws<IOException>(() => Io.Move(src, Path.Combine(root, "dest"), false));

        Assert.That(File.ReadAllText(late), Is.EqualTo("late"));
        Assert.That(File.GetAttributes(src), Is.EqualTo(before));
    }

    /// <summary>junction 経由で移動元自身を指す移動は拒否し、中身を残す。</summary>
    [Test]
    public void AFolderMovedOntoItselfThroughAJunction_IsRejected()
    {
        var name = nameof(AFolderMovedOntoItselfThroughAJunction_IsRejected);
        var (src, link) = CreateLinkedFolder(name);

        try
        {
            Assert.Throws<IOException>(() => Io.Move(src, link, false));
            Assert.That(Directory.Exists(src), Is.True);
        }
        finally { ReparsePointSafetyTest.DeleteJunction(link); }
    }

    /// <summary>junction 経由で移動元の配下を指す移動とコピーは、何も変えずに拒否する。</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void AFolderTransferredIntoItselfThroughAJunction_IsRejected(bool move)
    {
        var name = nameof(AFolderTransferredIntoItselfThroughAJunction_IsRejected);
        var (src, link) = CreateLinkedFolder($"{name}{move}");
        var file = Path.Combine(src, "file.txt");
        File.WriteAllText(file, "source");

        try
        {
            Assert.Throws<IOException>(() => Transfer(move, src, Path.Combine(link, new string('d', 100))));
            Assert.That(Directory.GetDirectories(src), Is.Empty);
            Assert.That(File.ReadAllText(file), Is.EqualTo("source"));
        }
        finally { ReparsePointSafetyTest.DeleteJunction(link); }
    }

    /// <summary>拡張長パス表記で移動元自身を指す移動は拒否する。</summary>
    [Test]
    public void AFolderMovedOntoItsExtendedLengthPath_IsRejected()
    {
        var src = Get(nameof(AFolderMovedOntoItsExtendedLengthPath_IsRejected));
        Directory.CreateDirectory(src);

        Assert.Throws<IOException>(() => Io.Move(src, @"\\?\" + Path.GetFullPath(src), false));

        Assert.That(Directory.Exists(src), Is.True);
    }

    /// <summary>移動元が junction の場合は、宛先がリンク先の配下でも、従来どおり再解析ポイントとして拒否する。</summary>
    [Test]
    public void AJunctionSource_IsStillRejectedAsAReparsePoint()
    {
        var (target, link) = CreateLinkedFolder(nameof(AJunctionSource_IsStillRejectedAsAReparsePoint));

        try
        {
            var ex = Assert.Throws<IOException>(() => Io.Copy(link, Path.Combine(target, "sub"), false));
            Assert.That(ex.Message, Does.StartWith("Refusing to copy reparse point"));
        }
        finally { ReparsePointSafetyTest.DeleteJunction(link); }
    }

    #endregion

    #region Helpers

    private (string Src, string Link) CreateLinkedFolder(string name)
    {
        var root = Get(name);
        var src  = Path.Combine(root, "real");
        var link = Path.Combine(root, "link");
        Directory.CreateDirectory(src);
        ReparsePointSafetyTest.CreateJunction(link, src);
        return (src, link);
    }

    private static void Transfer(bool move, string src, string dest)
    {
        if (move) Io.Move(src, dest, true);
        else Io.Copy(src, dest, true);
    }

    private sealed class LateFileController(string late) : IoController
    {
        private bool _added;

        public override IEnumerable<string> GetDirectories(string path, string pattern, SearchOption option)
        {
            if (!_added) File.WriteAllText(late, "late");
            _added = true;
            return base.GetDirectories(path, pattern, option);
        }
    }

    private (string Src, string Dest) CreateFiles(string name)
    {
        var root = Get(name);
        var src  = Path.Combine(root, "src.txt");
        var dest = Path.Combine(root, "dest.txt");
        Directory.CreateDirectory(root);
        File.WriteAllText(src, "source");
        File.WriteAllText(dest, "destination");
        return (src, dest);
    }

    private (string Src, string Dest) CreateFolders(string name)
    {
        var root = Get(name);
        var src  = Path.Combine(root, "src");
        var dest = Path.Combine(root, "dest");
        Directory.CreateDirectory(src);
        Directory.CreateDirectory(dest);
        File.WriteAllText(Path.Combine(src, "collision.txt"), "source");
        File.WriteAllText(Path.Combine(dest, "collision.txt"), "destination");
        return (src, dest);
    }

    private sealed class TimeFailureController(string dest) : IoController
    {
        public override void SetCreationTime(string path, System.DateTime time)
        {
            if (Path.GetFullPath(path) == Path.GetFullPath(dest)) throw new IOException("time failed");
            base.SetCreationTime(path, time);
        }
    }

    private sealed class BackupTimeFailureController : IoController
    {
        private bool _failed;

        public override void SetCreationTime(string path, System.DateTime time)
        {
            if (!_failed && Path.GetFileName(path).EndsWith(".bak"))
            {
                _failed = true;
                throw new IOException("backup time failed");
            }
            base.SetCreationTime(path, time);
        }
    }

    private sealed class RecordingIoController : IoController
    {
        public List<(string Source, string Destination)> Moves { get; } = [];

        public override void Move(string src, string dest)
        {
            Moves.Add((src, dest));
            base.Move(src, dest);
        }
    }

    #endregion
}
