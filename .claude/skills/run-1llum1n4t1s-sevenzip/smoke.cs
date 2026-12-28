#:project ../../../Libraries/Core/Cube.FileSystem.SevenZip.csproj
#:project ../../../Libraries/Cube.Core/Cube.Core.csproj
#:property TargetFramework=net11.0-windows8
#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:property GenerateDocumentationFile=false

// %TEMP% の使い捨てフォルダーで圧縮 → 展開し、内容が一致するか照合する。
using System.Security.Cryptography;
using Cube.FileSystem.SevenZip;

var root = Path.Combine(Path.GetTempPath(), "run-sevenzip-" + Guid.NewGuid().ToString("N"));
var source = Path.Combine(root, "source");
Directory.CreateDirectory(Path.Combine(source, "sub"));
var failed = 0;
void Check(string name, bool ok)
{
    Console.WriteLine($"{(ok ? "OK " : "NG ")} {name}");
    if (!ok) failed++;
}

static Dictionary<string, string> Snapshot(string dir) =>
    Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToDictionary(
        f => Path.GetRelativePath(dir, f),
        f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));

try
{
    File.WriteAllText(Path.Combine(source, "text.txt"), new string('a', 10_000));
    File.WriteAllText(Path.Combine(source, "sub", "日本語.txt"), "非 ASCII 名");
    File.WriteAllBytes(Path.Combine(source, "sub", "random.bin"), RandomNumberGenerator.GetBytes(65_536));
    var expected = Snapshot(source);

    foreach (var (format, ext, password) in new[] { (Format.SevenZip, "7z", ""), (Format.Zip, "zip", ""), (Format.SevenZip, "locked.7z", "smoke-pass") })
    {
        var archive = Path.Combine(root, "out." + ext);
        var output = Path.Combine(root, "extract-" + ext);

        using (var writer = new ArchiveWriter(format, new CompressionOption { Password = password }))
        {
            writer.Add(source);
            writer.Save(archive);
        }

        using (var reader = new ArchiveReader(archive, password))
        {
            reader.Save(output);
        }

        var actual = Snapshot(Path.Combine(output, "source"));
        var same = actual.Count == expected.Count && expected.All(e => actual.GetValueOrDefault(e.Key) == e.Value);
        Check($"{ext}: {new FileInfo(archive).Length} バイトに圧縮し {actual.Count} 件を展開して一致", same);
    }
}
finally
{
    Directory.Delete(root, true);
}

Console.WriteLine(failed == 0 ? "PASS" : $"FAIL ({failed})");
return failed == 0 ? 0 : 1;
