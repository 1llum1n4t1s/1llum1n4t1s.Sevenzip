using Cube.Tests.Fixtures;
using NUnit.Framework;
using System.IO;
using System.IO.Compression;
using System.Linq;
namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// SafePath の無害化が、エントリを黙って消したり予約名を見逃したりしないことを検証する。
/// </summary>
[TestFixture]
internal class SafePathTest : FileFixture
{
    #region Question mark segments

    /// <summary>先頭の「?」は、拡張長パス接頭辞の一部でなければ置換して残す。</summary>
    [TestCase("?", ExpectedResult = "_")]
    [TestCase(@"?\a.txt", ExpectedResult = @"_\a.txt")]
    [TestCase("?/a.txt", ExpectedResult = @"_\a.txt")]
    [TestCase(@"\?\a.txt", ExpectedResult = @"_\a.txt")]
    [TestCase(@"\\?\C:\a", ExpectedResult = @"C:\a")]
    [TestCase("//?/C:/a", ExpectedResult = @"C:\a")]
    public string AQuestionMarkSegment_IsRemovedOnlyAsPartOfThePrefix(string src) => new SafePath(src)
    {
        AllowInactivation = false,
        AllowUnc          = false,
    }.Value;

    /// <summary>名前が「?」の ZIP エントリは、置換した名前で展開される。</summary>
    [Test]
    public void AZipEntryNamedQuestionMark_IsExtracted()
    {
        var name = nameof(AZipEntryNamedQuestionMark_IsExtracted);
        var src  = Get(name, "src.zip");
        var dest = Get(name, "out");
        Directory.CreateDirectory(Get(name));

        using (var zip = ZipFile.Open(src, ZipArchiveMode.Create))
        {
            using var w = new StreamWriter(zip.CreateEntry("?").Open());
            w.Write("question");
        }

        using (var reader = new ArchiveReader(src)) reader.Save(dest);

        Assert.That(Directory.GetFiles(dest).Select(Path.GetFileName), Is.EqualTo(new[] { "_" }));
    }

    #endregion

    #region Reserved names

    /// <summary>予約名の後に空白が続く名前も無害化する。</summary>
    [TestCase("NUL .txt", ExpectedResult = "_NUL .txt")]
    [TestCase("con  .tar.gz", ExpectedResult = "_con  .tar.gz")]
    [TestCase("NULL.txt", ExpectedResult = "NULL.txt")]
    public string AReservedNameFollowedBySpaces_IsEscaped(string src) => new SafePath(src).Value;

    #endregion
}
