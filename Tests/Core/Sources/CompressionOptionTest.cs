/* ------------------------------------------------------------------------- */
//
// Copyright (c) 2010 CubeSoft, Inc.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Lesser General Public License as
// published by the Free Software Foundation, either version 3 of the
// License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU Lesser General Public License for more details.
//
// You should have received a copy of the GNU Lesser General Public License
// along with this program.  If not, see <http://www.gnu.org/licenses/>.
//
/* ------------------------------------------------------------------------- */
using System;
using NUnit.Framework;

namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// CompressionOption.Validate を、Save を通さず直接呼んで検証するテスト。
/// ディスクにも 7z.dll にも触れない純粋関数のテストである。
/// </summary>
[TestFixture]
internal class CompressionOptionTest
{
    #region VolumeSize

    /// <summary>VolumeSize が負値なら、ArgumentOutOfRangeException で拒否される。</summary>
    [Test]
    public void ANegativeVolumeSize_IsRejected()
    {
        var option = new CompressionOption { VolumeSize = -1 };

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => option.Validate(Format.SevenZip));

        Assert.That(ex.Message, Is.EqualTo(
            new ArgumentOutOfRangeException(
                "VolumeSize", -1L, "VolumeSize must be zero (no split) or positive.").Message));
    }

    /// <summary>VolumeSize が 0 (分割なし) なら、受け付けられる。</summary>
    [Test]
    public void AZeroVolumeSize_IsAccepted()
    {
        var option = new CompressionOption { VolumeSize = 0 };

        Assert.That(() => option.Validate(Format.SevenZip), Throws.Nothing);
    }

    /// <summary>VolumeSize が正値なら、受け付けられる。</summary>
    [Test]
    public void APositiveVolumeSize_IsAccepted()
    {
        var option = new CompressionOption { VolumeSize = 1 };

        Assert.That(() => option.Validate(Format.SevenZip), Throws.Nothing);
    }

    #endregion

    #region AtomicSave

    /// <summary>AtomicSave と正の VolumeSize の併用は、InvalidOperationException で拒否される。</summary>
    [Test]
    public void AtomicSaveWithAPositiveVolumeSize_IsRejected()
    {
        var option = new CompressionOption { AtomicSave = true, VolumeSize = 1 };

        var ex = Assert.Throws<InvalidOperationException>(() => option.Validate(Format.SevenZip));

        Assert.That(ex.Message, Is.EqualTo(
            "AtomicSave and VolumeSize > 0 cannot be combined. Disable one of the options."));
    }

    /// <summary>AtomicSave でも VolumeSize が 0 なら、受け付けられる。</summary>
    [Test]
    public void AtomicSaveWithAZeroVolumeSize_IsAccepted()
    {
        var option = new CompressionOption { AtomicSave = true, VolumeSize = 0 };

        Assert.That(() => option.Validate(Format.SevenZip), Throws.Nothing);
    }

    #endregion

    #region ThreadCount

    /// <summary>ThreadCount が負値なら、ArgumentOutOfRangeException で拒否される。</summary>
    [Test]
    public void ANegativeThreadCount_IsRejected()
    {
        var option = new CompressionOption { ThreadCount = -1 };

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => option.Validate(Format.SevenZip));

        Assert.That(ex.Message, Is.EqualTo(
            new ArgumentOutOfRangeException(
                "ThreadCount", -1, "ThreadCount must be zero (auto) or positive.").Message));
    }

    /// <summary>ThreadCount が 0 (自動) なら、受け付けられる。</summary>
    [Test]
    public void AZeroThreadCount_IsAccepted()
    {
        var option = new CompressionOption { ThreadCount = 0 };

        Assert.That(() => option.Validate(Format.SevenZip), Throws.Nothing);
    }

    #endregion

    #region Password

    /// <summary>Tar にパスワードを指定すると、InvalidOperationException で拒否される。</summary>
    [Test]
    public void ATarWithAPassword_IsRejected()
    {
        var option = new CompressionOption { Password = "secret" };

        var ex = Assert.Throws<InvalidOperationException>(() => option.Validate(Format.Tar));

        Assert.That(ex.Message, Is.EqualTo(
            "Format.Tar does not support encryption. Remove Password or switch to Format.SevenZip / Format.Zip."));
    }

    /// <summary>暗号化できない形式にパスワードを指定すると、InvalidOperationException で拒否される。</summary>
    [TestCase(Format.GZip)]
    [TestCase(Format.BZip2)]
    [TestCase(Format.XZ)]
    [TestCase(Format.Wim)]
    public void AFormatWithoutEncryptionWithAPassword_IsRejected(Format format)
    {
        var option = new CompressionOption { Password = "secret" };

        var ex = Assert.Throws<InvalidOperationException>(() => option.Validate(format));

        Assert.That(ex.Message, Is.EqualTo(
            $"Format.{format} does not support encryption. Remove Password or switch to Format.SevenZip / Format.Zip."));
    }

    /// <summary>Tar でもパスワードが空文字列なら、受け付けられる。</summary>
    [Test]
    public void ATarWithAnEmptyPassword_IsAccepted()
    {
        var option = new CompressionOption { Password = "" };

        Assert.That(() => option.Validate(Format.Tar), Throws.Nothing);
    }

    /// <summary>Tar でもパスワードが null なら、受け付けられる。</summary>
    [Test]
    public void ATarWithANullPassword_IsAccepted()
    {
        var option = new CompressionOption { Password = null };

        Assert.That(() => option.Validate(Format.Tar), Throws.Nothing);
    }

    /// <summary>暗号化に対応する形式 (Zip) では、パスワードが受け付けられる。</summary>
    [Test]
    public void AZipWithAPassword_IsAccepted()
    {
        var option = new CompressionOption { Password = "secret" };

        Assert.That(() => option.Validate(Format.Zip), Throws.Nothing);
    }

    /// <summary>暗号化に対応する形式 (7z) では、パスワードが受け付けられる。</summary>
    [Test]
    public void ASevenZipWithAPassword_IsAccepted()
    {
        var option = new CompressionOption { Password = "secret" };

        Assert.That(() => option.Validate(Format.SevenZip), Throws.Nothing);
    }

    #endregion
}
