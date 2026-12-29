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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// CompressionOptionSetter.Invoke が ISetProperties へ渡す名前と値の並び全体を、
/// 7z.dll を使わず fake の ISetProperties で検証するテスト。
/// </summary>
[TestFixture]
internal class CompressionOptionSetterTest
{
    #region Known options

    /// <summary>ZIP の既定値は、メソッド m、共通キー x と mt の順で渡される。</summary>
    [Test]
    public void ZipWithDefaultOptions_SetsMethodLevelAndThreads()
    {
        var actual = Invoke(Format.Zip, new CompressionOption());

        Assert.That(actual, Is.EqualTo(new List<(string, object)>
        {
            ("m", "Deflate"),
            ("x", 5u),
            ("mt", 1u),
        }));
    }

    /// <summary>7z の既定値は、メソッド 0、共通キー x と mt の順で渡される。</summary>
    [Test]
    public void SevenZipWithDefaultOptions_SetsMethodLevelAndThreads()
    {
        var actual = Invoke(Format.SevenZip, new CompressionOption());

        Assert.That(actual, Is.EqualTo(new List<(string, object)>
        {
            ("0", "Lzma"),
            ("x", 5u),
            ("mt", 1u),
        }));
    }

    /// <summary>形式固有の設定を持たない形式は、共通キー x と mt だけが渡される。</summary>
    [Test]
    public void AFormatWithoutSpecificSettings_SetsLevelAndThreadsOnly()
    {
        var actual = Invoke(Format.BZip2, new CompressionOption());

        Assert.That(actual, Is.EqualTo(new List<(string, object)>
        {
            ("x", 5u),
            ("mt", 1u),
        }));
    }

    /// <summary>ZIP のすべての既知オプションは、m、em、cp、x、mt の順で渡される。</summary>
    [Test]
    public void ZipWithEveryKnownOption_SetsThemInOrder()
    {
        var option = new CompressionOption
        {
            CompressionMethod = CompressionMethod.Lzma,
            EncryptionMethod = EncryptionMethod.Aes256,
            CodePage = CodePage.Utf8,
            CompressionLevel = CompressionLevel.High,
            ThreadCount = 4,
        };

        var actual = Invoke(Format.Zip, option);

        Assert.That(actual, Is.EqualTo(new List<(string, object)>
        {
            ("m", "Lzma"),
            ("em", "Aes256"),
            ("cp", 65001u),
            ("x", 7u),
            ("mt", 4u),
        }));
    }

    /// <summary>ZIP が対応しない圧縮メソッドは、m を渡さない。</summary>
    [Test]
    public void ZipWithAnUnsupportedMethod_OmitsTheMethod()
    {
        var option = new CompressionOption { CompressionMethod = CompressionMethod.GZip };

        var actual = Invoke(Format.Zip, option);

        Assert.That(actual, Is.EqualTo(new List<(string, object)>
        {
            ("x", 5u),
            ("mt", 1u),
        }));
    }

    #endregion

    #region CustomParameters

    /// <summary>ThreadCount が 0 (自動) なら mt を渡さず、7-Zip の既定に任せる。</summary>
    [Test]
    public void AnAutomaticThreadCount_OmitsTheThreadParameter()
    {
        var option = new CompressionOption { ThreadCount = 0 };

        var actual = Invoke(Format.Zip, option);

        Assert.That(actual.Select(e => e.Item1), Has.No.Member("mt"));
    }

    /// <summary>ZIP の m と同名のカスタム値は、既知の値を同じ位置で置き換える。</summary>
    [Test]
    public void ACustomMethod_ReplacesTheZipMethod()
    {
        var option = new CompressionOption
        {
            CompressionMethod = CompressionMethod.Lzma,
            EncryptionMethod = EncryptionMethod.Aes256,
            CustomParameters = new Dictionary<string, string> { ["m"] = "Copy" },
        };

        var actual = Invoke(Format.Zip, option);

        Assert.That(actual, Is.EqualTo(new List<(string, object)>
        {
            ("m", "Copy"),
            ("em", "Aes256"),
            ("x", 5u),
            ("mt", 1u),
        }));
    }

    /// <summary>ZIP の em と同名のカスタム値は、既知の値を同じ位置で置き換える。</summary>
    [Test]
    public void ACustomEncryption_ReplacesTheZipEncryption()
    {
        var option = new CompressionOption
        {
            CompressionMethod = CompressionMethod.Lzma,
            EncryptionMethod = EncryptionMethod.Aes256,
            CustomParameters = new Dictionary<string, string> { ["em"] = "ZipCrypto" },
        };

        var actual = Invoke(Format.Zip, option);

        Assert.That(actual, Is.EqualTo(new List<(string, object)>
        {
            ("m", "Lzma"),
            ("em", "ZipCrypto"),
            ("x", 5u),
            ("mt", 1u),
        }));
    }

    /// <summary>7z の 0 と同名のカスタム値は、既知の値を同じ位置で置き換える。</summary>
    [Test]
    public void ACustomMethod_ReplacesTheSevenZipMethod()
    {
        var option = new CompressionOption
        {
            CompressionMethod = CompressionMethod.Lzma,
            CustomParameters = new Dictionary<string, string> { ["0"] = "Copy" },
        };

        var actual = Invoke(Format.SevenZip, option);

        Assert.That(actual, Is.EqualTo(new List<(string, object)>
        {
            ("0", "Copy"),
            ("x", 5u),
            ("mt", 1u),
        }));
    }

    /// <summary>共通キー x と mt と同名のカスタム値は、数値を文字列で置き換える。</summary>
    [Test]
    public void CustomLevelAndThreads_ReplaceTheCommonKeys()
    {
        var option = new CompressionOption
        {
            CustomParameters = new Dictionary<string, string> { ["x"] = "9", ["mt"] = "off" },
        };

        var actual = Invoke(Format.BZip2, option);

        Assert.That(actual, Is.EqualTo(new List<(string, object)>
        {
            ("x", "9"),
            ("mt", "off"),
        }));
    }

    /// <summary>既知でないキーのカスタム値は、既知の値の後ろへ指定順に追加される。</summary>
    [Test]
    public void UnknownCustomKeys_AreAppendedInOrder()
    {
        var option = new CompressionOption
        {
            CustomParameters = new Dictionary<string, string> { ["b"] = "2", ["a"] = "1" },
        };

        var actual = Invoke(Format.BZip2, option);

        Assert.That(actual, Is.EqualTo(new List<(string, object)>
        {
            ("x", 5u),
            ("mt", 1u),
            ("b", "2"),
            ("a", "1"),
        }));
    }

    /// <summary>キーが空のカスタム値は、読み飛ばされる。</summary>
    [Test]
    public void AnEmptyCustomKey_IsSkipped()
    {
        var option = new CompressionOption
        {
            CustomParameters = new Dictionary<string, string> { [string.Empty] = "v", ["k"] = "1" },
        };

        var actual = Invoke(Format.BZip2, option);

        Assert.That(actual, Is.EqualTo(new List<(string, object)>
        {
            ("x", 5u),
            ("mt", 1u),
            ("k", "1"),
        }));
    }

    /// <summary>値が null のカスタム値は、空文字列として渡される。</summary>
    [Test]
    public void ANullCustomValue_IsSetAsAnEmptyString()
    {
        var option = new CompressionOption
        {
            CustomParameters = new Dictionary<string, string> { ["k"] = null },
        };

        var actual = Invoke(Format.BZip2, option);

        Assert.That(actual, Is.EqualTo(new List<(string, object)>
        {
            ("x", 5u),
            ("mt", 1u),
            ("k", string.Empty),
        }));
    }

    #endregion

    #region Destination

    /// <summary>設定先が null なら、何もせずに戻る。</summary>
    [Test]
    public void ANullDestination_IsIgnored()
    {
        var setter = CompressionOptionSetter.From(Format.Zip, new CompressionOption());

        Assert.That(() => setter.Invoke(null), Throws.Nothing);
    }

    /// <summary>設定先が失敗の HRESULT を返したら、メッセージ付きの IOException になる。</summary>
    [Test]
    public void AFailingDestination_ThrowsAnIOExceptionWithTheMessage()
    {
        var setter = new ZipOptionSetter(new CompressionOption());

        var ex = Assert.Throws<IOException>(() => setter.Invoke(new PropertiesStub(Failure)));

        Assert.That(ex.Message, Is.EqualTo("圧縮プロパティの設定に失敗しました (HRESULT: 0x80070057)"));
    }

    /// <summary>設定先が失敗の HRESULT を返したら、IOException の HResult にその値が入る。</summary>
    [Test]
    public void AFailingDestination_ThrowsAnIOExceptionWithTheHResult()
    {
        var setter = new ZipOptionSetter(new CompressionOption());

        var ex = Assert.Throws<IOException>(() => setter.Invoke(new PropertiesStub(Failure)));

        Assert.That(ex.HResult, Is.EqualTo(Failure));
    }

    #endregion

    #region Helpers

    private const int Failure = unchecked((int)0x80070057);

    private static List<(string, object)> Invoke(Format format, CompressionOption option)
    {
        var destination = new PropertiesStub();
        CompressionOptionSetter.From(format, option).Invoke(destination);
        return destination.Properties;
    }

    private sealed class PropertiesStub : ISetProperties
    {
        public PropertiesStub(int result = 0) => _result = result;

        public List<(string, object)> Properties { get; } = [];

        public int SetProperties(string[] names, IntPtr values, uint numProperties)
        {
            var size = Marshal.SizeOf<PropVariant>();
            for (var i = 0; i < numProperties; i++)
            {
                var value = Marshal.PtrToStructure<PropVariant>(
                    IntPtr.Add(values, checked((int)i) * size));
                Properties.Add((names[i], value.Object));
            }
            return _result;
        }

        private readonly int _result;
    }

    #endregion
}
