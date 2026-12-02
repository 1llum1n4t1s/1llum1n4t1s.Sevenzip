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
using System.IO;
using System.Linq;
namespace Cube.FileSystem.SevenZip.Tests;

/* ------------------------------------------------------------------------- */
///
/// ArchiveWriterRegressionTest
///
/// <summary>
/// ArchiveWriter の回帰テスト。
/// </summary>
///
/* ------------------------------------------------------------------------- */
[TestFixture]
internal class ArchiveWriterRegressionTest : FileFixture
{
    #region Tests

    /* --------------------------------------------------------------------- */
    ///
    /// ATarSavedOverALongerStream_HasTheLengthOfATarSavedOverAnEmptyOne
    ///
    /// <summary>
    /// 既存データより短い TAR を保存したとき、古い末尾を残さないこと。
    /// 新しい MemoryStream へ保存した長さと一致することで確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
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

    /* --------------------------------------------------------------------- */
    ///
    /// ATarSavedOverALongerStream_ReadsBackTheEntry
    ///
    /// <summary>
    /// 既存データより短い TAR を保存した Stream が、保存したエントリだけを
    /// 持つ TAR として読み戻せること。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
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

    /* --------------------------------------------------------------------- */
    ///
    /// ATarSavedOverALongerStream_IsReadAsTar
    ///
    /// <summary>
    /// 既存データより短い TAR を保存した Stream の形式が TAR と判定されること。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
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

    /* --------------------------------------------------------------------- */
    ///
    /// APrematureEndOfTheSource_ThrowsEndOfStreamException
    ///
    /// <summary>
    /// 分割元が想定より早く終端に達した場合に無限ループしないこと。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void APrematureEndOfTheSource_ThrowsEndOfStreamException()
    {
        using var source = new MemoryStream();
        using var destination = new MemoryStream();

        Assert.That(() => ArchiveWriter.CopyVolumeExactly(source, destination, new byte[16], 1),
            Throws.TypeOf<EndOfStreamException>());
    }

    #endregion

    #region Implementations

    /* --------------------------------------------------------------------- */
    ///
    /// SaveSampleTar
    ///
    /// <summary>
    /// Sample.txt を "sample.txt" として TAR 形式で保存する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private void SaveSampleTar(Stream dest)
    {
        using var writer = new ArchiveWriter(Format.Tar);
        writer.Add(GetSource("Sample.txt"), "sample.txt");
        writer.Save(dest);
    }

    #endregion
}
