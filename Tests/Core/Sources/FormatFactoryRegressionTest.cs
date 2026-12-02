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
using NUnit.Framework;
using System;
using System.IO;
namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// FormatFactory.From(Stream) を、実ファイルを使わずバイト列で検証するテスト。
/// </summary>
[TestFixture]
internal class FormatFactoryRegressionTest
{
    #region Arguments

    /// <summary>null のストリームは、ArgumentNullException で拒否される。</summary>
    [Test]
    public void ANullStream_IsRejected()
    {
        var ex = Assert.Throws<ArgumentNullException>(() => FormatFactory.From((Stream)null));

        Assert.That(ex.ParamName, Is.EqualTo("src"));
    }

    /// <summary>長さ 0 のストリームは、Unknown になる。</summary>
    [Test]
    public void AnEmptyStream_IsUnknown()
    {
        using var stream = new MemoryStream();

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Unknown));
    }

    #endregion

    #region Signatures

    /// <summary>先頭のシグネチャごとに、対応する形式が判定される。</summary>
    [TestCase("504B0304", Format.Zip)]
    [TestCase("504B0506", Format.Zip)]
    [TestCase("504B0606", Format.Zip)]
    [TestCase("504B0708", Format.Zip)]
    [TestCase("425A68", Format.BZip2)]
    [TestCase("526172211A0700", Format.Rar)]
    [TestCase("60EA", Format.Arj)]
    [TestCase("1F9D90", Format.Lzw)]
    [TestCase("377ABCAF271C", Format.SevenZip)]
    [TestCase("4D534346", Format.Cab)]
    [TestCase("5D00004000", Format.Lzma)]
    [TestCase("FD377A585A", Format.XZ)]
    [TestCase("526172211A070100", Format.Rar5)]
    [TestCase("464C56", Format.Flv)]
    [TestCase("465753", Format.Swf)]
    [TestCase("636F6E6563746978", Format.Vhd)]
    [TestCase("4D5A", Format.PE)]
    [TestCase("7F454C46", Format.Elf)]
    [TestCase("78617221", Format.Xar)]
    [TestCase("4D535749 4D000000", Format.Wim)]
    [TestCase("4344303031", Format.Iso)]
    [TestCase("49545346", Format.Chm)]
    [TestCase("EDABEEDB", Format.Rpm)]
    [TestCase("1F8B08", Format.GZip)]
    [TestCase("28B52FFD", Format.Zstd)]
    public void ASignature_IsDetected(string hex, Format expected)
    {
        using var stream = new MemoryStream(Convert.FromHexString(hex.Replace(" ", "")));

        Assert.That(FormatFactory.From(stream), Is.EqualTo(expected));
    }

    /// <summary>空の ZIP (EOCD レコードのみ) は、Zip と判定される。</summary>
    [Test]
    public void AnEmptyZip_IsZip()
    {
        using var stream = new MemoryStream(Convert.FromHexString(
            "504B0506" + "00000000" + "00000000" + "00000000" + "00000000" + "0000"));

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Zip));
    }

    /// <summary>シグネチャが途中までしか無いバイト列は、Unknown になる。</summary>
    [Test]
    public void ATruncatedSignature_IsUnknown()
    {
        using var stream = new MemoryStream(Convert.FromHexString("504B03"));

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Unknown));
    }

    /// <summary>0x78 だけの 1 バイトは、DMG とみなされず Unknown になる。</summary>
    [Test]
    public void ASingle78Byte_IsUnknown()
    {
        using var stream = new MemoryStream([0x78]);

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Unknown));
    }

    /// <summary>0x78 で始まる zlib 風のバイト列は、DMG とみなされず Unknown になる。</summary>
    [Test]
    public void AZlibLikePrefix_IsUnknown()
    {
        using var stream = new MemoryStream([0x78, 0x9C, 0x03, 0x00]);

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Unknown));
    }

    /// <summary>どのシグネチャにも当たらないバイト列は、Unknown になる。</summary>
    [Test]
    public void UnrelatedBytes_AreUnknown()
    {
        using var stream = new MemoryStream(Convert.FromHexString("0102030405060708"));

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Unknown));
    }

    #endregion

    #region Offset signatures

    /// <summary>オフセット 0x101 に ustar があれば、Tar と判定される。</summary>
    [Test]
    public void UstarAt0x101_IsTar()
    {
        using var stream = new MemoryStream(TarBytes());

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Tar));
    }

    /// <summary>ustar が 0x101 に最後まで届かないほど短いなら、Unknown になる。</summary>
    [Test]
    public void ATruncatedUstar_IsUnknown()
    {
        using var stream = new MemoryStream(TarBytes()[..0x104]);

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Unknown));
    }

    /// <summary>ustar が 0x101 以外にあっても、Tar とは判定されない。</summary>
    [Test]
    public void UstarAtAnotherOffset_IsUnknown()
    {
        var bytes = new byte[0x106];
        "ustar"u8.CopyTo(bytes.AsSpan(0x100));
        using var stream = new MemoryStream(bytes);

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Unknown));
    }

    /// <summary>オフセット 0x002 に -lh があれば、Lzh と判定される。</summary>
    [Test]
    public void LhAt0x002_IsLzh()
    {
        using var stream = new MemoryStream(Convert.FromHexString("0000" + "2D6C68" + "35"));

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Lzh));
    }

    /// <summary>-lh が 0x002 に最後まで届かないほど短いなら、Unknown になる。</summary>
    [Test]
    public void ATruncatedLh_IsUnknown()
    {
        using var stream = new MemoryStream(Convert.FromHexString("0000" + "2D6C"));

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Unknown));
    }

    /// <summary>先頭のシグネチャは、オフセット位置のシグネチャより優先される。</summary>
    [Test]
    public void AHeadSignature_WinsOverUstar()
    {
        var bytes = TarBytes();
        bytes[0] = 0x50;
        bytes[1] = 0x4B;
        bytes[2] = 0x03;
        bytes[3] = 0x04;
        using var stream = new MemoryStream(bytes);

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Zip));
    }

    /// <summary>ustar と -lh の両方があれば、Tar が優先される。</summary>
    [Test]
    public void Ustar_WinsOverLh()
    {
        var bytes = TarBytes();
        bytes[2] = 0x2D;
        bytes[3] = 0x6C;
        bytes[4] = 0x68;
        using var stream = new MemoryStream(bytes);

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Tar));
    }

    #endregion

    #region Position

    /// <summary>ストリームの先頭ではなく現在位置から読んで、シグネチャを判定する。</summary>
    [Test]
    public void ASignatureFromTheCurrentPosition_IsDetected()
    {
        using var stream = new MemoryStream([0x00, 0x00, 0x50, 0x4B, 0x06, 0x06]);
        stream.Position = 2;

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Zip));
    }

    /// <summary>シグネチャに当たった後は、読み取り位置が元に戻る。</summary>
    [Test]
    public void AfterASignature_ThePositionIsRestored()
    {
        using var stream = new MemoryStream([0x00, 0x00, 0x50, 0x4B, 0x07, 0x08]);
        stream.Position = 2;

        _ = FormatFactory.From(stream);

        Assert.That(stream.Position, Is.EqualTo(2));
    }

    /// <summary>オフセット位置の判定の後も、読み取り位置が元に戻る。</summary>
    [Test]
    public void AfterAnOffsetSignature_ThePositionIsRestored()
    {
        using var stream = new MemoryStream(TarBytes());
        stream.Position = 5;

        _ = FormatFactory.From(stream);

        Assert.That(stream.Position, Is.EqualTo(5));
    }

    /// <summary>Unknown と判定された後も、読み取り位置が元に戻る。</summary>
    [Test]
    public void AfterUnknown_ThePositionIsRestored()
    {
        using var stream = new MemoryStream([0x78, 0x9C, 0x03, 0x00]);
        stream.Position = 1;

        _ = FormatFactory.From(stream);

        Assert.That(stream.Position, Is.EqualTo(1));
    }

    /// <summary>末尾にいて 1 バイトも読めない場合も、読み取り位置が元に戻る。</summary>
    [Test]
    public void AtTheEnd_ThePositionIsRestored()
    {
        using var stream = new MemoryStream([0x50, 0x4B, 0x03, 0x04]);
        stream.Position = 4;

        _ = FormatFactory.From(stream);

        Assert.That(stream.Position, Is.EqualTo(4));
    }

    #endregion

    #region Short reads

    /// <summary>1 回に 1 バイトしか返さないストリームでも、シグネチャが判定される。</summary>
    [Test]
    public void ASignatureOnAShortReadingStream_IsDetected()
    {
        using var stream = new OneByteReadStream([0x00, 0x00, 0x50, 0x4B, 0x03, 0x04, 0x00, 0x00]);
        stream.Position = 2;

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Zip));
    }

    /// <summary>1 回に 1 バイトしか返さないストリームでも、ustar が判定される。</summary>
    [Test]
    public void UstarOnAShortReadingStream_IsTar()
    {
        using var stream = new OneByteReadStream(TarBytes());

        Assert.That(FormatFactory.From(stream), Is.EqualTo(Format.Tar));
    }

    #endregion

    #region Helpers

    /// <summary>オフセット 0x101 に ustar を持つ 0x106 バイトの列を返す。</summary>
    private static byte[] TarBytes()
    {
        var bytes = new byte[0x106];
        "ustar"u8.CopyTo(bytes.AsSpan(0x101));
        return bytes;
    }

    private sealed class OneByteReadStream(byte[] buffer) : MemoryStream(buffer)
    {
        public override int Read(byte[] buffer, int offset, int count) =>
            base.Read(buffer, offset, count > 1 ? 1 : count);

        public override int Read(Span<byte> buffer) =>
            base.Read(buffer[..(buffer.Length > 1 ? 1 : buffer.Length)]);
    }

    #endregion
}
