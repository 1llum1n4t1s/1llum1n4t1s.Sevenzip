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
using Cube.Tests.Fixtures;
using NUnit.Framework;
using System;
using System.IO;
using System.Linq;
namespace Cube.FileSystem.SevenZip.Tests;

///
/// ArchiveTestIntegrityTest
///
/// <summary>
/// Test() (テストモード展開) が暗号化書庫の破損を検知できることを検証する。
/// 利用側 (Lhamiel 等) は展開後の CRC 検証を reader.Test() に依存しており、
/// 「正しいパスワード + 破損データ → 例外」が成立しないと検証が素通りする。
/// あわせて Dispose 後の Items アクセスが明示的な ObjectDisposedException に
/// なること (NullReferenceException への退化防止) も検証する。
/// </summary>
///
[TestFixture]
internal class ArchiveTestIntegrityTest : FileFixture
{
    #region Tests

    /// <summary>
    /// 破損した暗号化書庫 (通常 / ヘッダー暗号化) は、正しいパスワードで開ける (ヘッダーが無傷のため)。
    /// </summary>
    [TestCase("Password.7z")]
    [TestCase("PasswordHeader.7z")]
    public void ACorruptedEncryptedArchive_IsOpenedWithTheCorrectPassword(string filename)
    {
        var src = Corrupted(filename);

        using var reader = new ArchiveReader(src, "password");

        Assert.That(reader.Items.Select(e => e.FullName), Is.EqualTo(Names));
    }

    /// <summary>
    /// 破損した暗号化書庫は、正しいパスワードの Test() が EncryptionException で検知する。
    /// </summary>
    /// <remarks>
    /// 7z のレイアウトは [32B 署名ヘッダ][packed streams][ヘッダ] の順なので、offset 36 は
    /// 確実に packed data 領域に入る。末尾のヘッダーは無傷なので、失敗は Test() で表面化する。
    /// 対照 (無傷の同じ書庫・同じパスワードでは Test() が例外を投げず、検知が「常に例外」で
    /// 空振りしていないこと) は <c>ArchiveReaderTest.Test</c> が担保する。
    /// </remarks>
    [TestCase("Password.7z")]
    [TestCase("PasswordHeader.7z")]
    public void ACorruptedEncryptedArchive_FailsTheTest(string filename)
    {
        var src = Corrupted(filename);
        using var reader = new ArchiveReader(src, "password");

        Assert.That(() => reader.Test(), Throws.TypeOf<EncryptionException>());
    }

    /// <summary>
    /// Filter で全エントリを除外すると、破損した書庫の Test() でも失敗しない。
    /// </summary>
    [Test]
    public void ACorruptedArchiveWithEveryEntryFiltered_PassesTheTest()
    {
        using var reader = new ArchiveReader(Corrupted("Password.7z"), "password",
            new ArchiveOption { Filter = _ => true });

        Assert.That(() => reader.Test(), Throws.Nothing);
    }

    /// <summary>
    /// Filter に一致しないエントリだけが Test() の対象になる。
    /// </summary>
    [Test]
    public void AFilteredTest_RaisesEventsOnlyForTheRest()
    {
        using var reader = new ArchiveReader(GetSource("Password.7z"), "password",
            new ArchiveOption { Filter = e => e.Name == "First.txt" });
        var tested = new System.Collections.Generic.List<string>();
        reader.FileExtracting += (_, e) => tested.Add(e.Target.FullName);

        reader.Test();

        Assert.That(tested, Is.EquivalentTo(new[] { "Password", @"Password\Second.txt" }));
    }

    /// <summary>
    /// Filter が投げた例外は、展開時と同じく SevenZipException の InnerException に入る。
    /// </summary>
    [Test]
    public void AFilterThatThrows_FailsTheTestWithSevenZipException()
    {
        using var reader = new ArchiveReader(GetSource("Password.7z"), "password",
            new ArchiveOption { Filter = _ => throw new InvalidOperationException("filter") });

        Assert.That(() => reader.Test(), Throws.TypeOf<SevenZipException>()
            .With.InnerException.TypeOf<InvalidOperationException>());
    }

    /// <summary>
    /// 書庫の一部だけを指定した検査でも、Filter に一致するエントリは除外される。
    /// </summary>
    [Test]
    public void AFilteredTestWithIndices_SkipsTheMatchedIndex()
    {
        using var reader = new ArchiveReader(Corrupted("Password.7z"), "password",
            new ArchiveOption { Filter = e => !e.IsDirectory });

        Assert.That(() => reader.Save(null, [0u, 1u, 2u], null), Throws.Nothing);
    }

    /// <summary>
    /// Dispose 後に取得済みの Items を参照すると、NullReferenceException ではなく
    /// ObjectDisposedException になる。
    /// </summary>
    /// <remarks>
    /// ガード追加前は _cache ??= が再生成され、null の _core への COM 呼び出しで
    /// NullReferenceException になり原因が分かりにくかった。
    /// </remarks>
    [Test]
    public void AnItemAfterDispose_ThrowsObjectDisposedException()
    {
        var src = Get(nameof(AnItemAfterDispose_ThrowsObjectDisposedException), "Password.7z");
        Io.CreateDirectory(Io.GetDirectoryName(src));
        File.Copy(GetSource("Password.7z"), src, overwrite: true);
        var reader = new ArchiveReader(src, "password");
        var items = reader.Items;
        reader.Dispose();

        Assert.That(() => _ = items[0], Throws.TypeOf<ObjectDisposedException>());
    }

    #endregion

    #region Helpers

    /// <summary>Password.7z と PasswordHeader.7z が持つエントリ名。</summary>
    private static readonly string[] Names = ["Password", @"Password\Second.txt", @"Password\First.txt"];

    /// <summary>書庫を作業用にコピーし、署名ヘッダー (32 bytes) 直後の packed data を 1 バイト反転して返す。</summary>
    private string Corrupted(string filename)
    {
        var dest = Get("Corrupted", filename);
        Io.CreateDirectory(Io.GetDirectoryName(dest));
        File.Copy(GetSource(filename), dest, overwrite: true);

        using var fs = new FileStream(dest, FileMode.Open, FileAccess.ReadWrite);
        fs.Position = 36;
        var b = fs.ReadByte();
        fs.Position = 36;
        fs.WriteByte((byte)(b ^ 0xFF));
        return dest;
    }

    #endregion
}
