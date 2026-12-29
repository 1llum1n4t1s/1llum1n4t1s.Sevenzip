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

///
/// ArchiveWriterRegressionTest
///
/// <summary>
/// ArchiveWriter の回帰テスト。
/// </summary>
///
[TestFixture]
internal class ArchiveWriterRegressionTest : FileFixture
{
    #region Tests

    ///
    /// ATarSavedOverALongerStream_HasTheLengthOfATarSavedOverAnEmptyOne
    ///
    /// <summary>
    /// 既存データより短い TAR を保存したとき、古い末尾を残さないこと。
    /// 新しい MemoryStream へ保存した長さと一致することで確認する。
    /// </summary>
    ///
    [Test]
    public void ATarSavedOverALongerStream_HasTheLengthOfATarSavedOverAnEmptyOne()
    {
        using var fresh = new MemoryStream();
        SaveSampleTar(fresh);

        using var reused = new MemoryStream();
        reused.Write(new byte[2 * 1024 * 1024]);
        reused.Position = 0;
        SaveSampleTar(reused);

        Assert.That(reused.Length, Is.EqualTo(fresh.Length));
    }

    ///
    /// ATarSavedOverALongerStream_ReadsBackTheEntry
    ///
    /// <summary>
    /// 既存データより短い TAR を保存した Stream が、保存したエントリだけを
    /// 持つ TAR として読み戻せること。
    /// </summary>
    ///
    [Test]
    public void ATarSavedOverALongerStream_ReadsBackTheEntry()
    {
        using var reused = new MemoryStream();
        reused.Write(new byte[2 * 1024 * 1024]);
        reused.Position = 0;
        SaveSampleTar(reused);

        reused.Position = 0;
        using var reader = new ArchiveReader(reused);

        Assert.That(reader.Items.Select(e => $"{e.FullName}:{e.Length}"),
            Is.EqualTo(new[] { "sample.txt:13" }));
    }

    ///
    /// ATarSavedOverALongerStream_IsReadAsTar
    ///
    /// <summary>
    /// 既存データより短い TAR を保存した Stream の形式が TAR と判定されること。
    /// </summary>
    ///
    [Test]
    public void ATarSavedOverALongerStream_IsReadAsTar()
    {
        using var reused = new MemoryStream();
        reused.Write(new byte[2 * 1024 * 1024]);
        reused.Position = 0;
        SaveSampleTar(reused);

        reused.Position = 0;
        using var reader = new ArchiveReader(reused);

        Assert.That(reader.Format, Is.EqualTo(Format.Tar));
    }

    ///
    /// APrematureEndOfTheSource_ThrowsEndOfStreamException
    ///
    /// <summary>
    /// 分割元が想定より早く終端に達した場合に無限ループしないこと。
    /// </summary>
    ///
    [Test]
    public void APrematureEndOfTheSource_ThrowsEndOfStreamException()
    {
        using var source = new MemoryStream();
        using var destination = new MemoryStream();

        Assert.That(() => ArchiveWriter.CopyVolumeExactly(source, destination, new byte[16], 1),
            Throws.TypeOf<EndOfStreamException>());
    }

    ///
    /// ASaveOverALongerStream_LeavesNoStaleTail
    ///
    /// <summary>
    /// TAR 以外の形式でも、長い Stream へ保存したとき古い末尾を残さないこと。
    /// </summary>
    ///
    [TestCase(Format.SevenZip)]
    [TestCase(Format.Zip)]
    [TestCase(Format.GZip)]
    [TestCase(Format.BZip2)]
    [TestCase(Format.XZ)]
    public void ASaveOverALongerStream_LeavesNoStaleTail(Format format)
    {
        using var fresh = new MemoryStream();
        SaveSample(format, fresh);

        using var reused = new MemoryStream();
        reused.Write(new byte[2 * 1024 * 1024]);
        reused.Position = 0;
        SaveSample(format, reused);

        Assert.That(reused.Length, Is.EqualTo(fresh.Length));
    }

    ///
    /// AnUpdateOverALongerStream_LeavesNoStaleTail
    ///
    /// <summary>
    /// 別の長い Stream へ Update したとき、古い末尾を残さないこと。
    /// </summary>
    ///
    [Test]
    public void AnUpdateOverALongerStream_LeavesNoStaleTail()
    {
        using var source = new MemoryStream();
        SaveSample(Format.SevenZip, source);
        using var writer = new ArchiveWriter(Format.SevenZip);
        writer.Add(GetSource("Sample.txt"), "added.txt");

        using var fresh = new MemoryStream();
        source.Position = 0;
        writer.Update(source, fresh);

        using var reused = new MemoryStream();
        reused.Write(new byte[2 * 1024 * 1024]);
        reused.Position = 0;
        source.Position = 0;
        writer.Update(source, reused);

        Assert.That(reused.Length, Is.EqualTo(fresh.Length));
    }

    ///
    /// ASaveFromAnOffset_KeepsTheDataBeforeIt
    ///
    /// <summary>
    /// 途中の位置から保存した場合、その手前のデータは残し、後ろの古い末尾だけを
    /// 切り詰めること。
    /// </summary>
    ///
    [Test]
    public void ASaveFromAnOffset_KeepsTheDataBeforeIt()
    {
        using var fresh = new MemoryStream();
        SaveSample(Format.GZip, fresh);

        using var reused = new MemoryStream();
        reused.Write(new byte[2 * 1024 * 1024]);
        reused.Position = 100;
        SaveSample(Format.GZip, reused);

        Assert.That(reused.Length, Is.EqualTo(100 + fresh.Length));
    }

    ///
    /// ASaveToAStreamThatCannotBeTruncated_Succeeds
    ///
    /// <summary>
    /// SetLength に対応しない Stream への保存は、失敗にしないこと。
    /// </summary>
    ///
    [Test]
    public void ASaveToAStreamThatCannotBeTruncated_Succeeds()
    {
        using var dest = new FixedLengthStream();
        dest.Write(new byte[2 * 1024 * 1024]);
        dest.Position = 0;

        Assert.That(() => SaveSample(Format.GZip, dest), Throws.Nothing);
    }

    #endregion

    #region Implementations

    private void SaveSample(Format format, Stream dest)
    {
        using var writer = new ArchiveWriter(format);
        writer.Add(GetSource("Sample.txt"), "sample.txt");
        writer.Save(dest);
    }

    private sealed class FixedLengthStream : MemoryStream
    {
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    ///
    /// SaveSampleTar
    ///
    /// <summary>
    /// Sample.txt を "sample.txt" として TAR 形式で保存する。
    /// </summary>
    ///
    private void SaveSampleTar(Stream dest)
    {
        using var writer = new ArchiveWriter(Format.Tar);
        writer.Add(GetSource("Sample.txt"), "sample.txt");
        writer.Save(dest);
    }

    #endregion
}
