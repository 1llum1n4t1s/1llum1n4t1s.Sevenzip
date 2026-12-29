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
using System.Text;
namespace Cube.FileSystem.SevenZip.Tests;

///
/// CallbackRegressionTest
///
/// <summary>
/// 7-Zip コールバック境界の回帰テスト。7z.dll と実書庫が要るものだけを置く。
/// コールバックを直接呼べるものは、OpenCallbackTest / UpdateCallbackTest /
/// ExtractCallbackTest / CallbackBaseTest / CallbackExtensionTest にある。
/// </summary>
///
[TestFixture]
internal class CallbackRegressionTest : FileFixture
{
    private const string TargetName = "third.txt";

    #region Solid archive

    /// <summary>ソリッド 7z の途中エントリを Stream へ部分展開すると、そのエントリの内容だけが得られる。</summary>
    [Test]
    public void AMiddleEntryOfASolidArchive_IsExtractedToAStream()
    {
        var archiveBytes = CreateSolidArchive();
        using var input = new MemoryStream(archiveBytes);
        using var reader = new ArchiveReader(input);
        using var output = new MemoryStream();

        reader.Extract(reader.Items.Single(e => e.FullName == TargetName).Index, output);

        Assert.That(output.ToArray(), Is.EqualTo(Encoding.UTF8.GetBytes(new string('C', 4096))));
    }

    /// <summary>ソリッド 7z の途中エントリを path へ部分展開すると、そのエントリのファイルだけが作られる。</summary>
    [Test]
    public void AMiddleEntryOfASolidArchive_IsExtractedToAPath()
    {
        var archiveBytes = CreateSolidArchive();
        var destination = Get(nameof(AMiddleEntryOfASolidArchive_IsExtractedToAPath));
        using (var input = new MemoryStream(archiveBytes))
        using (var reader = new ArchiveReader(input))
        {
            reader.Save(destination, [(uint)reader.Items.Single(e => e.FullName == TargetName).Index], null);
        }

        Assert.That(
            Directory.GetFiles(destination).Select(e => (Path.GetFileName(e), File.ReadAllBytes(e))),
            Is.EqualTo(new[] { (TargetName, Encoding.UTF8.GetBytes(new string('C', 4096))) }));
    }

    #endregion

    #region Multi-volume

    /// <summary>sourceHint の無い Stream 版の分割書庫は、SevenZipException で開けない。</summary>
    [Test]
    public void AMultiVolumeStreamWithoutASourceHint_IsRejected()
    {
        using var input = File.OpenRead(GetSource("SampleVolume.rar.001"));

        var error = Assert.Throws<SevenZipException>(() =>
        {
            using var _ = new ArchiveReader(input);
        });

        Assert.That(error.InnerException, Is.TypeOf<InvalidOperationException>());
    }

    /// <summary>sourceHint の無い Stream 版の分割書庫の失敗は、sourceHint の指定を求めるメッセージを持つ。</summary>
    [Test]
    public void AMultiVolumeStreamWithoutASourceHint_ExplainsTheHint()
    {
        using var input = File.OpenRead(GetSource("SampleVolume.rar.001"));

        var error = Assert.Throws<SevenZipException>(() =>
        {
            using var _ = new ArchiveReader(input);
        });

        Assert.That(error.InnerException?.Message, Is.EqualTo(
            "Opening additional archive volumes from a Stream requires sourceHint " +
            "to be the local path of the first volume."));
    }

    /// <summary>先頭ボリュームのパスを sourceHint に渡した Stream 版の分割書庫は、全ボリュームのエントリを列挙する。</summary>
    [Test]
    public void AMultiVolumeStreamWithASourceHint_ListsEveryEntry()
    {
        var source = GetSource("SampleVolume.rar.001");
        using var input = File.OpenRead(source);
        using var reader = new ArchiveReader(input, sourceHint: source);

        Assert.That(reader.Items.Select(e => e.FullName), Is.EqualTo(new[]
        {
            "Split\\Manual.pdf",
            "Split\\Sample1.txt",
            "Split\\Sample2.txt",
            "Split",
        }));
    }

    #endregion

    #region Throwing progress

    /// <summary>展開中に報告先が投げた例外は、どの状態で投げても InnerException に保たれる。</summary>
    [TestCase(ProgressState.Prepare)]
    [TestCase(ProgressState.Start)]
    [TestCase(ProgressState.Progress)]
    [TestCase(ProgressState.Success)]
    public void AProgressExceptionDuringExtraction_IsTheInnerException(ProgressState state)
    {
        using var reader = new ArchiveReader(new MemoryStream(CreateSolidArchive()));
        var error = new InvalidOperationException("report");
        var progress = new RecordingProgress { Handler = e => { if (e.State == state) throw error; } };

        var actual = Assert.Throws<SevenZipException>(
            () => reader.Save(Get(nameof(AProgressExceptionDuringExtraction_IsTheInnerException), $"{state}"), progress));

        Assert.That(actual.InnerException, Is.SameAs(error));
    }

    /// <summary>失敗の報告で投げた例外は、元の展開の失敗を置き換えない。</summary>
    [Test]
    public void AProgressExceptionOnFailed_KeepsTheExtractionError()
    {
        using var reader = new ArchiveReader(new MemoryStream(CreateSolidArchive()));
        var error = new IOException("output");
        using var output = new ThrowingWriteStream(error);
        var progress = new RecordingProgress
        {
            Handler = e => { if (e.State == ProgressState.Failed) throw new InvalidOperationException("report"); },
        };

        var actual = Assert.Throws<SevenZipException>(() => reader.Extract(0, output, progress));

        Assert.That(actual.InnerException, Is.SameAs(error));
    }

    /// <summary>圧縮中に報告先が投げた例外は、どの状態で投げても InnerException に保たれる。</summary>
    [Test]
    public void AProgressExceptionDuringCompression_IsTheInnerException(
        [Values(Format.SevenZip, Format.Zip)] Format format,
        [Values(ProgressState.Prepare, ProgressState.Start, ProgressState.Progress, ProgressState.Success)] ProgressState state)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(new string('A', 4096)));
        using var writer = new ArchiveWriter(format);
        writer.Add(input, "a.txt");
        var error = new InvalidOperationException("report");
        var progress = new RecordingProgress { Handler = e => { if (e.State == state) throw error; } };
        using var output = new MemoryStream();

        var actual = Assert.Throws<SevenZipException>(() => writer.Save(output, progress));

        Assert.That(actual.InnerException, Is.SameAs(error));
    }

    #endregion

    #region Helpers

    /// <summary>書き込みで指定の例外を投げる Stream。</summary>
    private sealed class ThrowingWriteStream(Exception error) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) => throw error;
        public override void Write(ReadOnlySpan<byte> buffer) => throw error;
    }

    /// <summary>3 つの 4 KiB エントリを持つソリッド 7z を、メモリ上に作る。</summary>
    private static byte[] CreateSolidArchive()
    {
        var payloads = new Dictionary<string, byte[]>
        {
            ["first.txt"]  = Encoding.UTF8.GetBytes(new string('A', 4096)),
            ["second.txt"] = Encoding.UTF8.GetBytes(new string('B', 4096)),
            [TargetName]   = Encoding.UTF8.GetBytes(new string('C', 4096)),
        };

        using var archive = new MemoryStream();
        using (var writer = new ArchiveWriter(Format.SevenZip))
        {
            foreach (var pair in payloads)
            {
                using var input = new MemoryStream(pair.Value);
                writer.Add(input, pair.Key);
            }
            writer.Save(archive);
        }
        return archive.ToArray();
    }

    #endregion
}
