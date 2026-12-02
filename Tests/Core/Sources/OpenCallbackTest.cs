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
using System.IO;
using System.Linq;
namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// OpenCallback.GetStream が追加ボリュームを開く経路（ResolveVolumePath）と Dispose を、
/// 7z.dll を使わず直接呼んで検証するテスト。
/// ボリューム名は 7z.dll から渡される外部入力なので、アーカイブと同じフォルダー配下へ拘束される。
/// </summary>
[TestFixture]
internal class OpenCallbackTest : FileFixture
{
    /// <summary>ボリュームを開けないときに 7z.dll へ返す S_FALSE。</summary>
    private const int SFalse = 1;

    private const string HintMessage =
        "Opening additional archive volumes from a Stream requires sourceHint " +
        "to be the local path of the first volume.";

    #region Resolved volumes

    /// <summary>アーカイブと同じフォルダーの相対名は、ボリュームとして開かれる。</summary>
    [Test]
    public void ASiblingByRelativeName_IsOpened()
    {
        var (source, root) = CreateVolumes(nameof(ASiblingByRelativeName_IsOpened));
        using var callback = new OpenCallback(source);

        var code = callback.GetStream("archive.rar.002", out var stream);

        Assert.That((code, stream is not null, callback.Streams.Count), Is.EqualTo((0, true, 1)));
    }

    /// <summary>アーカイブと同じフォルダーの絶対パスは、ボリュームとして開かれる。</summary>
    [Test]
    public void ASiblingByAbsolutePath_IsOpened()
    {
        var (source, root) = CreateVolumes(nameof(ASiblingByAbsolutePath_IsOpened));
        using var callback = new OpenCallback(source);

        var code = callback.GetStream(Path.Combine(root, "archive.rar.002"), out var stream);

        Assert.That((code, stream is not null), Is.EqualTo((0, true)));
    }

    /// <summary>スラッシュ区切りのサブフォルダー名は、アーカイブのフォルダー配下で解決される。</summary>
    [Test]
    public void ASubdirectoryByForwardSlashName_IsOpened()
    {
        var (source, root) = CreateVolumes(nameof(ASubdirectoryByForwardSlashName_IsOpened));
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        File.WriteAllText(Path.Combine(root, "sub", "archive.rar.002"), "nested");
        using var callback = new OpenCallback(source);

        var code = callback.GetStream("sub/archive.rar.002", out var stream);

        Assert.That((code, stream is not null), Is.EqualTo((0, true)));
    }

    /// <summary>アーカイブのフォルダー配下のサブフォルダーを指す絶対パスは、ボリュームとして開かれる。</summary>
    [Test]
    public void AnAbsolutePathInASubdirectory_IsOpened()
    {
        var (source, root) = CreateVolumes(nameof(AnAbsolutePathInASubdirectory_IsOpened));
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        File.WriteAllText(Path.Combine(root, "sub", "archive.rar.002"), "nested");
        using var callback = new OpenCallback(source);

        var code = callback.GetStream(Path.Combine(root, "sub", "archive.rar.002"), out var stream);

        Assert.That((code, stream is not null), Is.EqualTo((0, true)));
    }

    /// <summary>存在しないボリュームは、Success とストリームなしで通知し、7z.dll に開けた範囲を使わせる。</summary>
    [Test]
    public void AMissingVolume_IsReportedAsSuccessWithoutAStream()
    {
        var (source, _) = CreateVolumes(nameof(AMissingVolume_IsReportedAsSuccessWithoutAStream));
        using var callback = new OpenCallback(source);

        var code = callback.GetStream("archive.rar.003", out var stream);

        Assert.That((code, stream, callback.Streams.Count), Is.EqualTo((0, (IInStream)null, 0)));
    }

    #endregion

    #region Rejected volumes

    /// <summary>空のボリューム名は、S_FALSE で拒否される。</summary>
    [Test]
    public void AnEmptyName_IsRejectedWithSFalse()
    {
        var (source, _) = CreateVolumes(nameof(AnEmptyName_IsRejectedWithSFalse));
        using var callback = new OpenCallback(source);

        var code = callback.GetStream(string.Empty, out var stream);

        Assert.That((code, stream), Is.EqualTo((SFalse, (IInStream)null)));
    }

    /// <summary>アーカイブのフォルダーの外を指す絶対パスは、S_FALSE で拒否される。</summary>
    [Test]
    public void AnAbsolutePathOutsideTheDirectory_IsRejectedWithSFalse()
    {
        var (source, root) = CreateVolumes(nameof(AnAbsolutePathOutsideTheDirectory_IsRejectedWithSFalse));
        var outside = Path.Combine(Path.GetDirectoryName(root), "outside.rar.002");
        File.WriteAllText(outside, "outside");
        using var callback = new OpenCallback(source);

        var code = callback.GetStream(outside, out var stream);

        Assert.That((code, stream), Is.EqualTo((SFalse, (IInStream)null)));
    }

    /// <summary>親フォルダーへ遡る相対名は、S_FALSE で拒否される。</summary>
    [Test]
    public void AParentTraversal_IsRejectedWithSFalse()
    {
        var (source, root) = CreateVolumes(nameof(AParentTraversal_IsRejectedWithSFalse));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(root), "outside.rar.002"), "outside");
        using var callback = new OpenCallback(source);

        var code = callback.GetStream(Path.Combine("..", "outside.rar.002"), out var stream);

        Assert.That((code, stream), Is.EqualTo((SFalse, (IInStream)null)));
    }

    /// <summary>アーカイブのフォルダー自身を指す名前は、S_FALSE で拒否される。</summary>
    [Test]
    public void TheDirectoryItself_IsRejectedWithSFalse()
    {
        var (source, root) = CreateVolumes(nameof(TheDirectoryItself_IsRejectedWithSFalse));
        using var callback = new OpenCallback(source);

        var code = callback.GetStream(root, out var stream);

        Assert.That((code, stream), Is.EqualTo((SFalse, (IInStream)null)));
    }

    /// <summary>ファイル名に使えない文字を含む相対名は、S_FALSE で拒否される。</summary>
    [Test]
    public void ARelativeNameWithAnInvalidCharacter_IsRejectedWithSFalse()
    {
        var (source, _) = CreateVolumes(nameof(ARelativeNameWithAnInvalidCharacter_IsRejectedWithSFalse));
        using var callback = new OpenCallback(source);

        var code = callback.GetStream("archive|002", out var stream);

        Assert.That((code, stream), Is.EqualTo((SFalse, (IInStream)null)));
    }

    /// <summary>カレントフォルダーを指す相対名 (.) は、S_FALSE で拒否される。</summary>
    [Test]
    public void ACurrentDirectoryName_IsRejectedWithSFalse()
    {
        var (source, _) = CreateVolumes(nameof(ACurrentDirectoryName_IsRejectedWithSFalse));
        using var callback = new OpenCallback(source);

        var code = callback.GetStream(".", out var stream);

        Assert.That((code, stream), Is.EqualTo((SFalse, (IInStream)null)));
    }

    #endregion

    #region Failures

    /// <summary>ボリュームの I/O 例外は、COM 境界の手前で Exceptions へ保存され、UnknownError になる。</summary>
    [Test]
    public void ALockedVolume_IsCapturedAsUnknownError()
    {
        var (source, root) = CreateVolumes(nameof(ALockedVolume_IsCapturedAsUnknownError));
        using var locked = new FileStream(
            Path.Combine(root, "archive.rar.002"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var callback = new OpenCallback(source);

        var code = callback.GetStream("archive.rar.002", out var stream);

        Assert.That((code, stream), Is.EqualTo(((int)SevenZipCode.UnknownError, (IInStream)null)));
    }

    /// <summary>ロックされたボリュームの共有違反は、IOException (ERROR_SHARING_VIOLATION) として保存される。</summary>
    [Test]
    public void ALockedVolume_PushesASharingViolation()
    {
        var (source, root) = CreateVolumes(nameof(ALockedVolume_PushesASharingViolation));
        using var locked = new FileStream(
            Path.Combine(root, "archive.rar.002"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var callback = new OpenCallback(source);

        callback.GetStream("archive.rar.002", out _);

        Assert.That(
            callback.Exceptions.Select(e => (e.GetType(), e.HResult)),
            Is.EqualTo(new[] { (typeof(IOException), unchecked((int)0x80070020)) }));
    }

    /// <summary>sourceHint が無い Stream 版は、追加ボリュームを探さず UnknownError で失敗する。</summary>
    [Test]
    public void WithoutASourceHint_ReportsUnknownError()
    {
        using var callback = new OpenCallback(string.Empty);

        var code = callback.GetStream("archive.rar.002", out var stream);

        Assert.That((code, stream), Is.EqualTo(((int)SevenZipCode.UnknownError, (IInStream)null)));
    }

    /// <summary>sourceHint が無い Stream 版は、sourceHint の指定を求める InvalidOperationException を保存する。</summary>
    [Test]
    public void WithoutASourceHint_PushesTheHintMessage()
    {
        using var callback = new OpenCallback(string.Empty);

        callback.GetStream("archive.rar.002", out _);

        Assert.That(
            callback.Exceptions.Select(e => (e.GetType(), e.Message)),
            Is.EqualTo(new[] { (typeof(InvalidOperationException), HintMessage) }));
    }

    #endregion

    #region Dispose

    /// <summary>Dispose は、保持しているすべてのストリームを閉じる。</summary>
    [Test]
    public void Dispose_DisposesEveryStream()
    {
        var first = new FailingDisposeStream(null);
        var second = new FailingDisposeStream(null);
        var callback = new OpenCallback("archive.rar.001");
        callback.Streams.Add(new ArchiveStreamReader(first, dispose: true));
        callback.Streams.Add(new ArchiveStreamReader(second, dispose: true));

        callback.Dispose();

        Assert.That((first.Disposed, second.Disposed, callback.Streams.Count), Is.EqualTo((1, 1, 0)));
    }

    /// <summary>1 件だけ閉じるのに失敗したら、その例外をそのまま投げ、残りのストリームも閉じる。</summary>
    [Test]
    public void Dispose_WithOneFailure_ThrowsItAfterDisposingTheRest()
    {
        var error = new InvalidOperationException("first");
        var before = new FailingDisposeStream(null);
        var failing = new FailingDisposeStream(error);
        var after = new FailingDisposeStream(null);
        var callback = new OpenCallback("archive.rar.001");
        foreach (var e in new[] { before, failing, after })
            callback.Streams.Add(new ArchiveStreamReader(e, dispose: true));

        var actual = Assert.Throws<InvalidOperationException>(() => callback.Dispose());

        Assert.That(
            (actual, before.Disposed, after.Disposed, callback.Streams.Count),
            Is.EqualTo((error, 1, 1, 0)));
    }

    /// <summary>2 件以上閉じるのに失敗したら、すべての例外を持つ AggregateException を投げる。</summary>
    [Test]
    public void Dispose_WithTwoFailures_ThrowsAnAggregateException()
    {
        var first = new InvalidOperationException("first");
        var second = new IOException("second");
        var callback = new OpenCallback("archive.rar.001");
        callback.Streams.Add(new ArchiveStreamReader(new FailingDisposeStream(first), dispose: true));
        callback.Streams.Add(new ArchiveStreamReader(new FailingDisposeStream(second), dispose: true));

        var actual = Assert.Throws<AggregateException>(() => callback.Dispose());

        Assert.That(
            (actual.Message, actual.InnerExceptions.ToArray()),
            Is.EqualTo(("Multiple archive streams failed to dispose. (first) (second)", new Exception[] { first, second })));
    }

    /// <summary>ファイナライザー経路では、ストリームを閉じずに、保持だけを手放す。</summary>
    [Test]
    public void DisposeFromTheFinalizer_ForgetsTheStreamsWithoutDisposingThem()
    {
        var stream = new FailingDisposeStream(null);
        var callback = new FinalizerProbe("archive.rar.001");
        callback.Streams.Add(new ArchiveStreamReader(stream, dispose: true));

        callback.DisposeFromTheFinalizer();

        Assert.That((stream.Disposed, callback.Streams.Count), Is.EqualTo((0, 0)));
    }

    #endregion

    #region Helpers

    /// <summary>volumes フォルダーに、1 つ目と 2 つ目のボリュームを作る。</summary>
    private (string Source, string Root) CreateVolumes(string name)
    {
        var root = Path.Combine(Get(name), "volumes");
        Directory.CreateDirectory(root);
        var source = Path.Combine(root, "archive.rar.001");
        File.WriteAllText(source, "first");
        File.WriteAllText(Path.Combine(root, "archive.rar.002"), "second");
        return (source, root);
    }

    private sealed class FinalizerProbe : OpenCallback
    {
        public FinalizerProbe(string src) : base(src) { }

        public void DisposeFromTheFinalizer() => Dispose(false);
    }

    #endregion
}
