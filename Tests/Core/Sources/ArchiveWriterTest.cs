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
using Cube.Reflection.Extensions;
using Cube.Tests.Fixtures;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
namespace Cube.FileSystem.SevenZip.Tests;

/* ------------------------------------------------------------------------- */
///
/// ArchiveWriterTest
///
/// <summary>
/// Tests the ArchiveWriter class.
/// </summary>
///
/* ------------------------------------------------------------------------- */
[TestFixture]
internal class ArchiveWriterTest : FileFixture
{
    #region Tests

    /* --------------------------------------------------------------------- */
    ///
    /// Save
    ///
    /// <summary>
    /// Tests the Save and related methods to create an archive file.
    /// The result is the format followed by the entries of the created
    /// archive, which is opened again with the reader.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [TestCaseSource(nameof(TestCases))]
    public string[] Save(string filename, Format format, string[] src, CompressionOption options)
    {
        var dest = Get(filename);

        using (var obj = new ArchiveWriter(format, options ?? new()))
        {
            foreach (var e in src) obj.Add(GetSource(e));
            obj.Save(dest);
            obj.Clear();
        }

        using var reader = new ArchiveReader(dest, options?.Password ?? string.Empty);
        return [reader.Format.ToString(), .. reader.Items.Select(Describe)];
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Save_PasswordedZip_PassesTheTestWithThePassword
    ///
    /// <summary>
    /// パスワード付きで作成した ZIP が、同じパスワードで整合性検査を通ることを
    /// 確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [TestCase(EncryptionMethod.Default)]
    [TestCase(EncryptionMethod.Aes256)]
    public void Save_PasswordedZip_PassesTheTestWithThePassword(EncryptionMethod method)
    {
        var dest = Get($"{nameof(Save_PasswordedZip_PassesTheTestWithThePassword)}{method}.zip");
        Create(dest, method);

        using var reader = new ArchiveReader(dest, "password");

        Assert.That(() => reader.Test(), Throws.Nothing);
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Save_PasswordedZip_FailsTheTestWithAWrongPassword
    ///
    /// <summary>
    /// パスワード付きで作成した ZIP が、誤ったパスワードの整合性検査で
    /// EncryptionException になる (実際に暗号化されている) ことを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [TestCase(EncryptionMethod.Default)]
    [TestCase(EncryptionMethod.Aes256)]
    public void Save_PasswordedZip_FailsTheTestWithAWrongPassword(EncryptionMethod method)
    {
        var dest = Get($"{nameof(Save_PasswordedZip_FailsTheTestWithAWrongPassword)}{method}.zip");
        Create(dest, method);

        using var reader = new ArchiveReader(dest, "wrong");

        Assert.That(() => reader.Test(), Throws.TypeOf<EncryptionException>());
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Save_PasswordedZip_StoresTheCompressionMethodOfTheEncryption
    ///
    /// <summary>
    /// 最初のローカルファイルヘッダーの圧縮方式が、AES では 99、ZipCrypto では
    /// 元の方式 (13 バイトの Sample.txt は圧縮が効かず Store = 0) になることで、
    /// 指定した暗号化方式が使われたことを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [TestCase(EncryptionMethod.Default, ExpectedResult = 0)]
    [TestCase(EncryptionMethod.Aes256,  ExpectedResult = 99)]
    public int Save_PasswordedZip_StoresTheCompressionMethodOfTheEncryption(EncryptionMethod method)
    {
        var dest = Get($"{nameof(Save_PasswordedZip_StoresTheCompressionMethodOfTheEncryption)}{method}.zip");
        Create(dest, method);

        // ローカルファイルヘッダー: 署名 4 バイト + 必要バージョン 2 + フラグ 2 + 圧縮方式 2
        return BitConverter.ToUInt16(File.ReadAllBytes(dest), 8);
    }

    #endregion

    #region Implementations

    /* --------------------------------------------------------------------- */
    ///
    /// Create
    ///
    /// <summary>
    /// パスワード "password" 付きの ZIP を作成する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private void Create(string dest, EncryptionMethod method)
    {
        using var obj = new ArchiveWriter(Format.Zip, new()
        {
            Password         = "password",
            EncryptionMethod = method,
        });
        obj.Add(GetSource("Sample.txt"));
        obj.Save(dest);
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Describe
    ///
    /// <summary>
    /// エントリを「名前:サイズ」(ディレクトリは「名前 (dir)」) の文字列にする。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private static string Describe(ArchiveEntity e) =>
        e.IsDirectory ? $"{e.FullName} (dir)" : $"{e.FullName}:{e.Length}";

    /* --------------------------------------------------------------------- */
    ///
    /// Expect
    ///
    /// <summary>
    /// 期待値 (形式名の次にエントリの一覧) を作成する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private static string[] Expect(Format format, params string[] entries) =>
        [format.ToString(), .. entries];

    #endregion

    #region TestCases

    /* --------------------------------------------------------------------- */
    ///
    /// TestCases
    ///
    /// <summary>
    /// Gets the test cases.
    /// </summary>
    ///
    /// <remarks>
    /// The test cases should be specified in the following order:
    /// - Path to save
    /// - Archive format
    /// - Source files
    /// - Archive options
    /// The expected value is the format and the entries of the archive.
    /// </remarks>
    ///
    /* --------------------------------------------------------------------- */
    private static IEnumerable<TestCaseData> TestCases
    {
        get
        {
            var n = 0;

            // Sample.txt + Sample 00..01 から作成した ZIP / 7z / TAR の全エントリ
            string[] both =
            [
                "Sample.txt:13",
                "Sample 00..01 (dir)",
                @"Sample 00..01\Dot 2018.02.13.txt:6",
                @"Sample 00..01\Empty.txt:0",
                @"Sample 00..01\FileInDirectory.txt:35181",
                @"Sample 00..01\Filter.txt:6",
                @"Sample 00..01\FilterDirectory (dir)",
                @"Sample 00..01\FilterDirectory\Filter.txt:6",
                @"Sample 00..01\FilterDirectory\Sample.txt:6",
            ];

            yield return new TestCaseData(
                $"{n++:000}-ZipSingle.zip",
                Format.Zip,
                new[] { "Sample.txt" },
                null
            ).Returns(Expect(Format.Zip, "Sample.txt:13"));

            yield return new TestCaseData(
                $"{n++:000}-ZipDirectory.zip",
                Format.Zip,
                new[] { "Sample 00..01" },
                null
            ).Returns(Expect(Format.Zip, both[1..]));

            yield return new TestCaseData(
                $"{n++:000}-ZipFast.zip",
                Format.Zip,
                new[] { "Sample.txt", "Sample 00..01" },
                new CompressionOption { CompressionLevel = CompressionLevel.Fast }
            ).Returns(Expect(Format.Zip, both));

            yield return new TestCaseData(
                $"{n++:000}-ZipUltra.zip",
                Format.Zip,
                new[] { "Sample.txt", "Sample 00..01" },
                new CompressionOption
                {
                    CompressionLevel = CompressionLevel.Ultra,
                    ThreadCount      = Environment.ProcessorCount,
                }
            ).Returns(Expect(Format.Zip, both));

            yield return new TestCaseData(
                $"{n++:000}-ZipDotFolder.zip",
                Format.Zip,
                new[] { "Sample.txt", ".Sample" },
                new CompressionOption
                {
                    CompressionLevel = CompressionLevel.Normal,
                    ThreadCount      = Environment.ProcessorCount,
                }
            ).Returns(Expect(Format.Zip,
                "Sample.txt:13",
                ".Sample (dir)",
                @".Sample\.Sample.txt:6",
                @".Sample\Empty.txt:0",
                @".Sample\Filter.txt:6"
            ));

            yield return new TestCaseData(
                $"{n++:000}-ZipLzma.zip",
                Format.Zip,
                new[] { "Sample.txt", "Sample 00..01" },
                new CompressionOption { CompressionMethod = CompressionMethod.Lzma }
            ).Returns(Expect(Format.Zip, both));

            yield return new TestCaseData(
                $"{n++:000}-ZipPassword.zip",
                Format.Zip,
                new[] { "Sample.txt" },
                new CompressionOption { Password = "password" }
            ).Returns(Expect(Format.Zip, "Sample.txt:13"));

            yield return new TestCaseData(
                $"{n++:000}-ZipPasswordSymbol.zip",
                Format.Zip,
                new[] { "Sample.txt" },
                new CompressionOption { Password = "[{<#$%@?!&|+-*/=^~,._>}]" }
            ).Returns(Expect(Format.Zip, "Sample.txt:13"));

            // 7-Zip 本家 26.00 は ZipCrypto/AES 共に非 ASCII パスワードでの ZIP 作成を
            // E_INVALIDARG で拒否する (7z.exe CLI でも再現)。25.01 までは許容されていたため
            // upstream regression と判断し、CJK パスワード書き込みテストは削除。
            yield return new TestCaseData(
                $"{n++:000}-ZipPasswordAes256.zip",
                Format.Zip,
                new[] { "Sample.txt" },
                new CompressionOption
                {
                    Password         = "password",
                    EncryptionMethod = EncryptionMethod.Aes256,
                }
            ).Returns(Expect(Format.Zip, "Sample.txt:13"));

            yield return new TestCaseData(
                $"{n++:000}-7zLzma2.7z",
                Format.SevenZip,
                new[] { "Sample.txt", "Sample 00..01" },
                new CompressionOption
                {
                    CompressionLevel  = CompressionLevel.High,
                    CompressionMethod = CompressionMethod.Lzma2,
                }
            ).Returns(Expect(Format.SevenZip,
                // 7z は書き込み時にディレクトリ → ファイルの順へ並べ替える
                "Sample 00..01 (dir)",
                @"Sample 00..01\FilterDirectory (dir)",
                @"Sample 00..01\Empty.txt:0",
                @"Sample 00..01\Dot 2018.02.13.txt:6",
                @"Sample 00..01\FileInDirectory.txt:35181",
                @"Sample 00..01\Filter.txt:6",
                @"Sample 00..01\FilterDirectory\Filter.txt:6",
                @"Sample 00..01\FilterDirectory\Sample.txt:6",
                "Sample.txt:13"
            ));

            yield return new TestCaseData(
                $"{n++:000}-BZip2.bz",
                Format.BZip2,
                new[] { "Sample.txt" },
                new CompressionOption()
            ).Returns(Expect(Format.BZip2, "010-BZip2:0")); // BZip2 は伸長後のサイズを持たない

            yield return new TestCaseData(
                $"{n++:000}-GZip.gz",
                Format.GZip,
                new[] { "Sample.txt" },
                new CompressionOption()
            ).Returns(Expect(Format.GZip, "Sample.txt:13")); // GZip は元のファイル名を保持する

            yield return new TestCaseData(
                $"{n++:000}-Xz.xz",
                Format.XZ,
                new[] { "Sample.txt" },
                new CompressionOption()
            ).Returns(Expect(Format.XZ, "012-Xz:13"));

            yield return new TestCaseData(
                $"{n++:000}-Tar.tar",
                Format.Tar,
                new[] { "Sample.txt", "Sample 00..01" },
                null
            ).Returns(Expect(Format.Tar, both));

            yield return new TestCaseData(
                $"{n++:000}-Tar.tar.gz",
                Format.Tar,
                new[] { "Sample.txt", "Sample 00..01" },
                new CompressionOption
                {
                    CompressionMethod = CompressionMethod.GZip,
                    CompressionLevel  = CompressionLevel.Ultra,
                }
            ).Returns(Expect(Format.GZip, "014-Tar.tar:43520")); // 内包する TAR のサイズ

            yield return new TestCaseData(
                $"{n++:000}-Tar.tar.bz",
                Format.Tar,
                new[] { "Sample.txt", "Sample 00..01" },
                new CompressionOption
                {
                    CompressionMethod = CompressionMethod.BZip2,
                    CompressionLevel  = CompressionLevel.Ultra,
                }
            ).Returns(Expect(Format.BZip2, "015-Tar.tar:0"));

            yield return new TestCaseData(
                $"{n++:000}-Tar.tar.xz",
                Format.Tar,
                new[] { "Sample.txt", "Sample 00..01" },
                new CompressionOption
                {
                    CompressionMethod = CompressionMethod.XZ,
                    CompressionLevel  = CompressionLevel.Ultra,
                }
            ).Returns(Expect(Format.XZ, "016-Tar.tar:43520"));
        }
    }

    #endregion
}
