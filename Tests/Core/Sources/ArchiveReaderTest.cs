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
using Cube.Text.Extensions;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
namespace Cube.FileSystem.SevenZip.Tests;

/* ------------------------------------------------------------------------- */
///
/// ArchiveReaderTest
///
/// <summary>
/// Tests the ArchiveReader class.
/// </summary>
///
/* ------------------------------------------------------------------------- */
[TestFixture]
internal class ArchiveReaderTest : FileFixture
{
    #region Tests

    /* --------------------------------------------------------------------- */
    ///
    /// Extract
    ///
    /// <summary>
    /// Tests the Save method with the specified archive.
    /// </summary>
    ///
    /// <param name="filename">対象アーカイブ名。</param>
    /// <param name="password">パスワード。不要な場合は空文字。</param>
    /// <param name="codePage">
    /// エントリ名のデコードに使うコードページ。
    /// 既定の <see cref="CodePage.Oem"/> は「OS の非 Unicode プログラム用コードページに従う」を
    /// 意味するため、UTF-8 フラグ (bit11) の立っていない非 ASCII 名を含むアーカイブでは
    /// 実行環境のロケールによって結果が変わる。そのようなアーカイブは実体のエンコーディングを
    /// 明示指定してロケール非依存にする (TestCases のコメント参照)。
    /// </param>
    ///
    /* --------------------------------------------------------------------- */
    [TestCaseSource(nameof(TestCases))]
    public void Extract(string filename, string password, CodePage codePage = CodePage.Oem) => RunPasswordCase(password, () =>
    {
        var src  = GetSource(filename);
        var dest = Get(nameof(Extract), filename);

        using var archive = new ArchiveReader(src, password, new() { CodePage = codePage });
        archive.Save(dest);

        Assert.That(Observe(dest, filename), Is.EqualTo(Expect(filename)));
    }, $"{filename}, {password}");

    /* --------------------------------------------------------------------- */
    ///
    /// Extract_Lite
    ///
    /// <summary>
    /// Tests the Save method with the specified archive.
    /// </summary>
    ///
    /// <remarks>
    /// This is a simple test to check if the decompression process has
    /// been completed successfully by the number of decompressed files.
    /// </remarks>
    ///
    /* --------------------------------------------------------------------- */
    [TestCaseSource(nameof(LiteCases))]
    public int Extract_Lite(string filename)
    {
        var src  = GetSource(filename);
        var dest = Get(nameof(Extract_Lite), filename);
        var cnt  = new Counter();

        using (var obj = new ArchiveReader(src)) obj.Save(dest, cnt);

        return cnt.Results[ProgressState.Success];
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Test_Lite
    ///
    /// <summary>
    /// <see cref="TestCases"/> に含まれない <see cref="Extract_Lite"/> の
    /// アーカイブを、展開せずにテストモードで検査できることを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [TestCaseSource(nameof(LiteArchives))]
    public void Test_Lite(string filename)
    {
        using var obj = new ArchiveReader(GetSource(filename));
        Assert.That(() => obj.Test(), Throws.Nothing);
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Test
    ///
    /// <summary>
    /// Tests the Test method with the specified archive in test mode.
    /// </summary>
    ///
    /// <param name="filename">対象アーカイブ名。</param>
    /// <param name="password">パスワード。不要な場合は空文字。</param>
    /// <param name="codePage">
    /// エントリ名のデコードに使うコードページ。<see cref="TestCases"/> を
    /// <see cref="Extract"/> と共有しているため同じシグネチャを持つ。
    /// </param>
    ///
    /* --------------------------------------------------------------------- */
    [TestCaseSource(nameof(TestCases))]
    public void Test(string filename, string password, CodePage codePage = CodePage.Oem) => RunPasswordCase(password, () => {
        var src = GetSource(filename);
        using var archive = new ArchiveReader(src, password, new() { CodePage = codePage });
        archive.Test();
    }, $"{filename}, {password}");

    /* --------------------------------------------------------------------- */
    ///
    /// Extract_ZipSlipWin
    ///
    /// <summary>
    /// バックスラッシュを含む zip-slip エントリ名が destDir 外に漏洩しないこと
    /// を検証する。25.01 時代はエントリ名が "Temp\evil.txt" として保存されたが、
    /// 26.00 は Windows 禁止文字を Private Use Area にエスケープする。本テストは
    /// ファイル名のフォーマットに依存せず、次の 2 点だけを検証する：
    ///   1. 抽出操作が例外なく完了すること。
    ///   2. destDir の外に副作用（エスケープされたファイル）が作られないこと。
    /// </summary>
    ///
    /// <remarks>
    /// 書庫の生エントリ名は "..\..\(中略)..\Temp\evil.txt" で、漏洩した場合の書き込み先は
    /// destDir と同じドライブの "\Temp\evil.txt" になる。destDir 内を列挙するだけでは
    /// 外部への漏洩を検出できないため、展開前後で (1) このフィクスチャの Results 全体
    /// (destDir の親を含む) と (2) 漏洩先の絶対パスの状態を比較する。
    /// </remarks>
    ///
    /* --------------------------------------------------------------------- */
    [TestCase("ZipSlipWin.zip")]
    [TestCase("ZipSlipWin.tar")]
    public void Extract_ZipSlipWin(string filename)
    {
        var src  = GetSource(filename);
        var dest = Get(nameof(Extract_ZipSlipWin), filename);
        var destFull = Path.GetFullPath(dest);
        var escaped  = Path.Combine(Path.GetPathRoot(destFull), "Temp", "evil.txt");

        // destDir とその祖先は展開で作られる正当なエントリなので、比較前に作っておく
        Directory.CreateDirectory(destFull);
        var outsideBefore = SnapshotOutside(Results, destFull);
        var escapedBefore = Stat(escaped);

        using (var archive = new ArchiveReader(src, ""))
        {
            archive.Save(dest);
        }

        // 漏洩の有無を 1 つの値へまとめて比べる。
        //   Outside     … destDir 外 (親ディレクトリ以上) に作られた・変更されたエントリ
        //   Escaped     … 書庫の生エントリ名が指す漏洩先が作られた・変更されたか
        //   NotInside   … destDir 配下に収まっていない展開済みファイル
        //   GoodKept    … 既知の良性ファイル good.txt が名前変更なく残っているか
        var outsideAfter = SnapshotOutside(Results, destFull);
        var files = Io.GetFiles(dest, "*", SearchOption.AllDirectories);

        Assert.That(new Leak(
            string.Join("\n", outsideAfter.Except(outsideBefore)),
            Stat(escaped) != escapedBefore,
            string.Join("\n", files.Where(e => !Path.GetFullPath(e).StartsWith(destFull, StringComparison.Ordinal))),
            new Entity(Io.Combine(dest, "good.txt")).Exists
        ), Is.EqualTo(new Leak(string.Empty, false, string.Empty, true)));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Extract_SampleUnixSjis
    ///
    /// <summary>
    /// Unix 系ツールで作成された SJIS エンコードのファイル名を含む ZIP を
    /// CodePage.Japanese 指定で開き、日本語ファイル名が復元されることを確認する。
    /// </summary>
    ///
    /// <remarks>
    /// 7-Zip 本家 26.00 は bit11 (EFS) が立っていない ZIP について、システム
    /// ロケールに応じた自動デコードを行わない。Cube フォーク版 (Babel) では
    /// 自動検出されていたが、本家切り替えに伴い明示的な指定が必須となった。
    /// </remarks>
    ///
    /* --------------------------------------------------------------------- */
    [Test]
    public void Extract_SampleUnixSjis()
    {
        var src  = GetSource("SampleUnixSjis.zip");
        var dest = Get(nameof(Extract_SampleUnixSjis));

        using var archive = new ArchiveReader(src, "", new() { CodePage = CodePage.Japanese });
        archive.Save(dest);

        Assert.That(Observe(dest, "SampleUnixSjis.zip"), Is.EqualTo(Expect("SampleUnixSjis.zip")));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Extract_WithCodePage
    ///
    /// <summary>
    /// ArchiveWriter と同じ <see cref="CodePage"/> で作成した ZIP を展開すると、
    /// 日本語のエントリ名がそのまま復元されることを確認する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [TestCase(CodePage.Utf8)]
    [TestCase(CodePage.Japanese)]
    public void Extract_WithCodePage(CodePage cp)
    {
        var name = "日本語のファイル名.txt";
        var src  = Get(name);
        var zip  = Get($"{nameof(Extract_WithCodePage)}{cp}.zip");
        var dest = Get(nameof(Extract_WithCodePage), $"{cp}");

        Io.Copy(GetSource("Sample.txt"), src, true);

        // Writer 側で同じ CodePage を指定して ZIP を作成
        using (var writer = new ArchiveWriter(Format.Zip, new() { CodePage = cp }))
        {
            writer.Add(src);
            writer.Save(zip);
        }

        // Reader 側で CodePage を指定して開き、展開された名前を確認する
        using (var reader = new ArchiveReader(zip, "", new() { CodePage = cp })) reader.Save(dest);

        Assert.That(Directory.EnumerateFileSystemEntries(dest, "*", SearchOption.AllDirectories)
                             .Select(e => Path.GetRelativePath(dest, e)),
            Is.EqualTo(new[] { name }));
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Items_ExplicitCodePage_ReadsExpectedNames
    ///
    /// <summary>
    /// UTF-8 フラグ (bit11) の立っていないアーカイブについて、正しい
    /// <see cref="CodePage"/> を明示するとエントリ名が期待値の全体と一致することを確認する。
    /// </summary>
    ///
    /// <remarks>
    /// <para>
    /// これは「ロケール非依存になったこと」の機械的な根拠となる回帰テストの片方である。
    /// 正しい CodePage で期待名が得られること (本テスト) と、<b>誤った CodePage では
    /// 得られない</b>こと (<see cref="Items_WrongCodePage_DoesNotReadExpectedNames"/>) の
    /// 両方を確認することで、デコードが OS の非 Unicode プログラム用コードページではなく
    /// 指定値によって決まっていると言える (指定が無視されていれば、どちらの指定でも
    /// ホストのコードページに従った同一の結果になるはずである)。
    /// </para>
    /// <para>
    /// 各アーカイブの実体エンコーディングは生バイト列から判定した。
    /// SampleComma.zip / SampleKanji.zip は cp932 でのみ、SampleMac.zip は utf-8 でのみ
    /// デコード可能である。
    /// </para>
    /// </remarks>
    ///
    /* --------------------------------------------------------------------- */
    [TestCase("SampleComma.zip", CodePage.Japanese)]
    [TestCase("SampleKanji.zip", CodePage.Japanese)]
    [TestCase("SampleMac.zip",   CodePage.Utf8)]
    public void Items_ExplicitCodePage_ReadsExpectedNames(string filename, CodePage correct) =>
        Assert.That(ItemNames(GetSource(filename), correct), Is.EqualTo(AnswerNames(filename)));

    /* --------------------------------------------------------------------- */
    ///
    /// Items_WrongCodePage_DoesNotReadExpectedNames
    ///
    /// <summary>
    /// 誤った <see cref="CodePage"/> を明示すると期待名が得られないことを確認する。
    /// 得られる場合は CodePage 指定が無視されており、ホストのロケール依存が残っている。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    [TestCase("SampleComma.zip", CodePage.Utf8)]
    [TestCase("SampleKanji.zip", CodePage.Utf8)]
    [TestCase("SampleMac.zip",   CodePage.Japanese)]
    public void Items_WrongCodePage_DoesNotReadExpectedNames(string filename, CodePage wrong) =>
        Assert.That(ItemNames(GetSource(filename), wrong), Is.Not.EqualTo(AnswerNames(filename)));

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
    /* --------------------------------------------------------------------- */
    public static IEnumerable<TestCaseData> TestCases
    {
        get
        {
            yield return new TestCaseData("Sample.zip", "");
            yield return new TestCaseData("SampleEmpty.zip", "");
            yield return new TestCaseData("SampleReadOnly.zip", "");
            yield return new TestCaseData("SampleVolume.zip", "");
            yield return new TestCaseData("SampleVolume.rar.001", "");
            // 以下 3 件は UTF-8 フラグ (bit11) が立っていない非 ASCII 名を含むため、
            // CodePage を明示しないと OS の非 Unicode プログラム用コードページ依存になる
            // (ja-JP では通るが en-US runner では文字化けして期待パスが見つからない)。
            // 実体のエンコーディングは各アーカイブの生バイト列から判定した:
            //   SampleComma.zip / SampleKanji.zip … cp932 でのみデコード可 → Japanese
            //   SampleMac.zip                     … utf-8 でのみデコード可 (NFD) → Utf8
            yield return new TestCaseData("SampleComma.zip", "", CodePage.Japanese);
            yield return new TestCaseData("SampleMac.zip", "", CodePage.Utf8);
            // SampleUtf8.zip は非 ASCII エントリに bit11 が立っているので指定不要。
            yield return new TestCaseData("SampleUtf8.zip", "");
            yield return new TestCaseData("SampleKanji.zip", "", CodePage.Japanese);
            // SampleUnixSjis.zip は CodePage 指定が必須のため Extract_SampleUnixSjis で個別に扱う。
            yield return new TestCaseData("Sample 2018.02.13.zip", "");
            yield return new TestCaseData("Sample..DoubleDot.zip", "");
            yield return new TestCaseData("Sample.tar", "");
            yield return new TestCaseData("Sample.tar.bz2", "");
            yield return new TestCaseData("Sample.tar.gz", "");
            yield return new TestCaseData("Sample.tar.lzma", "");
            yield return new TestCaseData("Sample.tar.z", "");
            yield return new TestCaseData("Sample.taz", "");
            yield return new TestCaseData("Sample.tb2", "");
            yield return new TestCaseData("Sample.tbz", "");
            yield return new TestCaseData("Sample.tgz", "");
            yield return new TestCaseData("Sample.txz", "");
            yield return new TestCaseData("Sample.txt.bz2", "");
            yield return new TestCaseData("Sample.txt.gz", "");
            yield return new TestCaseData("Sample.txt.xz", "");
            yield return new TestCaseData("Sample.arj", "");
            yield return new TestCaseData("Sample.flv", "");
            yield return new TestCaseData("Sample.jar", "");
            yield return new TestCaseData("Sample.lha", "");
            yield return new TestCaseData("Sample.lzh", "");
            yield return new TestCaseData("Sample.rar", "");
            yield return new TestCaseData("Sample.rar5", "");
            yield return new TestCaseData("SampleEmpty.rar", "");
            yield return new TestCaseData("SampleEmpty.7z", "");
            yield return new TestCaseData("Password.7z", "password");
            yield return new TestCaseData("PasswordHeader.7z", "password");
            yield return new TestCaseData("PasswordSymbol01.zip", "()[]{}<>");
            yield return new TestCaseData("PasswordSymbol02.zip", "\\#$%@?");
            yield return new TestCaseData("PasswordSymbol03.zip", "!&|+-*/=");
            yield return new TestCaseData("PasswordSymbol04.zip", "\"'^~`,._");
            yield return new TestCaseData("PasswordJapanese01.zip", "日本語パスワード");
            yield return new TestCaseData("PasswordJapanese02.zip", "ｶﾞｷﾞｸﾞｹﾞｺﾞﾊﾟﾋﾟﾌﾟﾍﾟﾎﾟ");
            yield return new TestCaseData("InvalidSymbol.zip", "");
            yield return new TestCaseData("InvalidReserved.zip", "");
            yield return new TestCaseData("ZipSlip.zip", "");
            yield return new TestCaseData("ZipSlip.tar", "");
            // ZipSlipWin.{zip,tar} は 26.00 がサニタイズ後のファイル名を
            // Private Use Area (U+F02F/U+F05C) にエスケープするため期待値と一致しない。
            // destDir 外への漏洩防止のみを Extract_ZipSlipWin で検証する。
        }
    }

    /* --------------------------------------------------------------------- */
    ///
    /// LiteCases
    ///
    /// <summary>
    /// Gets the archives of <see cref="Extract_Lite"/> with the number of
    /// extracted files.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    public static IEnumerable<TestCaseData> LiteCases => s_lite
        .Select(e => new TestCaseData(e.Name).Returns(e.Count));

    /* --------------------------------------------------------------------- */
    ///
    /// LiteArchives
    ///
    /// <summary>
    /// Gets the archive names of <see cref="LiteCases"/>.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    public static IEnumerable<string> LiteArchives => s_lite.Select(e => e.Name);

    private static readonly (string Name, int Count)[] s_lite =
    [
        ("Sample.cab",   3),
        ("Sample.chm",  89),
        ("Sample.cpio",  5),
        ("Sample.docx", 13),
        ("Sample.exe",   4),
        ("Sample.nupkg", 5),
        ("Sample.pptx", 40),
        ("Sample.xlsx", 14),
    ];

    #endregion

    #region Others

    /* --------------------------------------------------------------------- */
    ///
    /// Expected
    ///
    /// <summary>
    /// Represents the expected values.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private class Expected
    {
        public long Length { get; set; }
        public uint Crc { get; set; }
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Extracted
    ///
    /// <summary>
    /// 展開されたエントリ 1 件の、期待値と比較する観測値。存在しないエントリは
    /// 長さ -1・日時なしで表す。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private sealed record Extracted(string Name, long Length, uint Crc, bool Stamped);

    /* --------------------------------------------------------------------- */
    ///
    /// Leak
    ///
    /// <summary>
    /// zip-slip の漏洩の有無をまとめた観測値。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private sealed record Leak(string Outside, bool Escaped, string NotInside, bool GoodKept);

    /* --------------------------------------------------------------------- */
    ///
    /// Expect
    ///
    /// <summary>
    /// 期待 CSV から、全エントリが日時を持って展開された場合の期待値を作成する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private IList<Extracted> Expect(string filename) => GetAnswer(filename)
        .Select(e => new Extracted(e.Key, e.Value.Length, e.Value.Crc, true))
        .ToList();

    /* --------------------------------------------------------------------- */
    ///
    /// Observe
    ///
    /// <summary>
    /// 期待 CSV の各エントリについて、展開結果の長さ・CRC・日時の有無を観測する。
    /// </summary>
    ///
    /// <remarks>
    /// 期待 CSV の CRC は書庫に記録された CRC (7-Zip の kpidCrc)。0 はディレクトリまたは
    /// CRC 未記録 (TAR 等) を表すため比較せず、期待値をそのまま返す。長さが一致しても
    /// 内容が壊れている展開を検出する。LHA / LZH は書庫形式として CRC-16 を記録するため
    /// CRC-16 で比較する。
    /// </remarks>
    ///
    /* --------------------------------------------------------------------- */
    private IList<Extracted> Observe(string dest, string filename) => GetAnswer(filename).Select(cmp =>
    {
        var fi = FindEntity(dest, cmp.Key);
        if (!fi.Exists) return new Extracted(cmp.Key, -1, 0, false);

        var crc = cmp.Value.Crc;
        if (crc != 0 && !fi.IsDirectory)
        {
            var lha = filename.EndsWith(".lzh", StringComparison.OrdinalIgnoreCase) ||
                      filename.EndsWith(".lha", StringComparison.OrdinalIgnoreCase);
            crc = lha ? Crc16(fi.FullName) : Crc32(fi.FullName);
        }

        var stamped = fi.CreationTime != DateTime.MinValue &&
                      fi.LastWriteTime != DateTime.MinValue &&
                      fi.LastAccessTime != DateTime.MinValue;
        return new Extracted(cmp.Key, fi.Length, crc, stamped);
    }).ToList();

    /* --------------------------------------------------------------------- */
    ///
    /// ItemNames
    ///
    /// <summary>
    /// 指定した <see cref="CodePage"/> で開いた書庫のエントリ名を、NFC へ正規化して
    /// 昇順で返す (NFD 格納の SampleMac に備える)。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private static IList<string> ItemNames(string src, CodePage codePage)
    {
        using var reader = new ArchiveReader(src, "", new() { CodePage = codePage });
        return reader.Items
                     .Select(e => e.FullName.Normalize(NormalizationForm.FormC))
                     .Order(StringComparer.Ordinal)
                     .ToList();
    }

    /* --------------------------------------------------------------------- */
    ///
    /// AnswerNames
    ///
    /// <summary>
    /// 期待 CSV のエントリ名を、NFC へ正規化して昇順で返す。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private IList<string> AnswerNames(string filename) => GetAnswer(filename).Keys
        .Select(e => e.Normalize(NormalizationForm.FormC))
        .Order(StringComparer.Ordinal)
        .ToList();

    /* --------------------------------------------------------------------- */
    ///
    /// GetAnswer
    ///
    /// <summary>
    /// Gets the expected results of the specified archive.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private IDictionary<string, Expected> GetAnswer(string filename)
    {
        var src = GetSource("Expected", $"{filename}.txt");
        var dest = new Dictionary<string, Expected>();
        foreach (var line in File.ReadLines(src, Encoding.UTF8))
        {
            var row = ParseCsvLine(line);
            if (row.Count < 3) continue;
            dest.Add(row[0].Trim(), new Expected
            {
                Length = long.Parse(row[1].Trim()),
                Crc    = uint.Parse(row[2].Trim())
            });
        }
        return dest;
    }

    /* --------------------------------------------------------------------- */
    ///
    /// FindEntity
    ///
    /// <summary>
    /// Mac 製 ZIP (SampleMac.zip) は Unicode NFD でファイル名を格納し、
    /// NTFS はその形式をそのまま保存する。期待値が NFC の場合、単純な
    /// <see cref="Entity.Exists"/> チェックは失敗するため、NFD 形式で
    /// フォールバック検索する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private static Entity FindEntity(string dest, string key)
    {
        var fi = new Entity(Io.Combine(dest, key));
        if (fi.Exists) return fi;

        var nfd = key.Normalize(NormalizationForm.FormD);
        if (nfd != key)
        {
            var alt = new Entity(Io.Combine(dest, nfd));
            if (alt.Exists) return alt;
        }

        // どの形式でも見つからなかった場合はオリジナルのキーで返し、呼び出し側で Assert を失敗させる。
        return fi;
    }

    /// <summary>
    /// Parses a CSV line (comma-delimited, fields may be enclosed in double quotes).
    /// </summary>
    private static IList<string> ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var i = 0;
        while (i < line.Length)
        {
            if (line[i] == '"')
            {
                var start = i + 1;
                i = start;
                while (i < line.Length)
                {
                    if (line[i] == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { i += 2; continue; }
                        fields.Add(line[start..i].Replace("\"\"", "\""));
                        i++;
                        if (i < line.Length && line[i] == ',') i++;
                        break;
                    }
                    i++;
                }
                continue;
            }
            var comma = line.IndexOf(',', i);
            if (comma < 0)
            {
                fields.Add(line[i..].Trim());
                break;
            }
            fields.Add(line[i..comma].Trim());
            i = comma + 1;
        }
        return fields;
    }

    /* --------------------------------------------------------------------- */
    ///
    /// SnapshotOutside
    ///
    /// <summary>
    /// 指定ディレクトリ配下のうち、除外ディレクトリ外の全エントリの
    /// ファイルは「パス|長さ|更新日時」、ディレクトリはパスとして列挙する。
    /// </summary>
    ///
    /// <remarks>
    /// 再解析ポイントは辿らない (他テストが残した junction 経由で外部を走査しない)。
    /// </remarks>
    ///
    /* --------------------------------------------------------------------- */
    private static HashSet<string> SnapshotOutside(string root, string exclude)
    {
        var prefix  = exclude.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip      = FileAttributes.ReparsePoint,
            IgnoreInaccessible    = true,
        };
        return new DirectoryInfo(root)
            .EnumerateFileSystemInfos("*", options)
            .Where(e => !e.FullName.Equals(exclude, StringComparison.OrdinalIgnoreCase) &&
                        !e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            // ディレクトリは存在だけを比較する。列挙で得るディレクトリの更新日時は親の
            // インデックス由来で遅延更新されるため、直前の他テストの書き込みで揺れる。
            .Select(e => e is FileInfo f ? $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}" : e.FullName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Stat
    ///
    /// <summary>
    /// ファイルの有無・長さ・更新日時を比較用の文字列で返す。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private static string Stat(string path)
    {
        var fi = new FileInfo(path);
        return fi.Exists ? $"{fi.Length}|{fi.LastWriteTimeUtc.Ticks}" : "(none)";
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Crc32
    ///
    /// <summary>
    /// ファイル内容の CRC-32 (IEEE 802.3、ZIP / 7z と同じ反転多項式 0xEDB88320) を計算する。
    /// </summary>
    ///
    /// <remarks>
    /// System.IO.Hashing はパッケージ追加 (packages.lock.json の変更) を伴うため使わず、
    /// テーブル方式で自前実装する。
    /// </remarks>
    ///
    /* --------------------------------------------------------------------- */
    private static uint Crc32(string path)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in File.ReadAllBytes(path)) crc = s_crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    /* --------------------------------------------------------------------- */
    ///
    /// Crc16
    ///
    /// <summary>
    /// ファイル内容の CRC-16/ARC (LHA が記録する CRC、反転多項式 0xA001) を計算する。
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    private static uint Crc16(string path)
    {
        var crc = 0u;
        foreach (var b in File.ReadAllBytes(path))
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xA001u ^ (crc >> 1) : crc >> 1;
        }
        return crc;
    }

    private static readonly uint[] s_crcTable =Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    /* --------------------------------------------------------------------- */
    ///
    /// RunPasswordCase
    ///
    /// <summary>
    /// 非 ASCII (CJK 等) のパスワードを使うケースだけを <see cref="IgnoreCultureError"/> で
    /// 包んで実行し、それ以外はそのまま実行する。
    /// </summary>
    ///
    /// <remarks>
    /// ASCII パスワードや無パスワードのケースで EncryptionException が出るのは
    /// ロケールと無関係な不具合なので、非 ja-JP 環境でも Ignore せず失敗させる。
    /// </remarks>
    ///
    /* --------------------------------------------------------------------- */
    private void RunPasswordCase(string password, Action action, string message)
    {
        if (password is not null && password.Any(c => c > 0x7F)) IgnoreCultureError(action, message);
        else action();
    }

    /* --------------------------------------------------------------------- */
    ///
    /// IgnoreCultureError
    ///
    /// <summary>
    /// Checks if the thrown exception is the EncryptionException class.
    /// </summary>
    ///
    /// <remarks>
    /// 非 ASCII パスワード (PasswordJapanese01/02 等) は、書庫作成時のパスワード
    /// エンコーディングが実行環境のコードページに依存するため、非 ja-JP 環境で
    /// EncryptionException になる場合に限り無視する。呼び出しは
    /// <see cref="RunPasswordCase"/> 経由とし、ロケール依存を隠す用途に使わない。
    /// </remarks>
    ///
    /* --------------------------------------------------------------------- */
    private void IgnoreCultureError(Action action, string message)
    {
        try { action(); }
        catch (EncryptionException)
        {
            var code = CultureInfo.CurrentCulture.Name;
            if (!code.FuzzyEquals("ja-JP")) Assert.Ignore(message);
            else throw;
        }
    }

    #endregion
}
