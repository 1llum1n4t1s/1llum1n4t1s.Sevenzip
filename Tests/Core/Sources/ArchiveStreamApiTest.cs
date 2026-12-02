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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
namespace Cube.FileSystem.SevenZip.Tests;

/* ------------------------------------------------------------------------- */
///
/// ArchiveStreamApiTest
///
/// <summary>
/// Stream ベース API（ArchiveReader(Stream) / Extract(index, Stream) /
/// ArchiveWriter.Save(Stream) / Update(Stream, Stream)）および新規追加
/// オプション群の回帰テスト。
/// </summary>
///
/// <remarks>
/// FormatFactory.From(Stream) の判定は FormatFactoryRegressionTest が、
/// IncludeEmptyDirectories = false の除外は ArchiveWriterExTest が検証する。
/// </remarks>
///
/* ------------------------------------------------------------------------- */
[TestFixture]
internal class ArchiveStreamApiTest : FileFixture
{
    #region Reader

    /// <summary>Stream 経由で開いた ZIP は、Format.Zip と判定される。</summary>
    [Test]
    public void Reader_Stream_OpenExistingZip_DetectsTheFormat()
    {
        using var stream = File.OpenRead(GetSource("Sample.zip"));
        using var reader = new ArchiveReader(stream);

        Assert.That(reader.Format, Is.EqualTo(Format.Zip));
    }

    /// <summary>Stream 経由で開いた ZIP は、path 版と同じエントリが列挙される。</summary>
    [Test]
    public void Reader_Stream_OpenExistingZip_ListsTheSameEntries()
    {
        using var stream = File.OpenRead(GetSource("Sample.zip"));
        using var reader = new ArchiveReader(stream);

        Assert.That(reader.Items.Select(e => e.FullName), Is.EqualTo(SampleZipNames));
    }

    /// <summary>Stream 版の ArchiveReader は、Source が空文字になる。</summary>
    [Test]
    public void Reader_Stream_OpenExistingZip_HasAnEmptySource()
    {
        using var stream = File.OpenRead(GetSource("Sample.zip"));
        using var reader = new ArchiveReader(stream);

        Assert.That(reader.Source, Is.Empty);
    }

    /// <summary>Extract(index, Stream) は、path 版で展開したファイルと同じバイト列をメモリへ展開する。</summary>
    [Test]
    public void Reader_ExtractSingleEntryToStream()
    {
        var src  = GetSource("Sample.zip");
        var dest = Get(nameof(Reader_ExtractSingleEntryToStream));

        // path 版で全展開した結果を期待値とする
        using (var expectedReader = new ArchiveReader(src)) expectedReader.Save(dest);

        using var archive = new ArchiveReader(src);
        var target = archive.Items.First(e => !e.IsDirectory);
        using var output = new MemoryStream();
        archive.Extract(target.Index, output);

        Assert.That(output.ToArray(), Is.EqualTo(File.ReadAllBytes(Io.Combine(dest, target.FullName))));
    }

    /// <summary>Stream の読み取りが失敗すると、元の例外が SevenZipException の InnerException に残る。</summary>
    [Test]
    public void Reader_Stream_ReadFailurePreservesOriginalException()
    {
        using var input = new ThrowingReadStream(File.ReadAllBytes(GetSource("Sample.zip")));

        var error = Assert.Throws<SevenZipException>(() =>
        {
            using var _ = new ArchiveReader(Format.Zip, input, (IQuery<string>)null, new ArchiveOption());
        });

        Assert.That(error.InnerException, Is.TypeOf<IOException>().And.Message.EqualTo("read failed"));
    }

    /// <summary>展開先 Stream の書き込みが失敗すると、元の例外が SevenZipException の InnerException に残る。</summary>
    [Test]
    public void Reader_ExtractToStream_WriteFailurePreservesOriginalException()
    {
        using var reader = new ArchiveReader(GetSource("Sample.zip"));
        using var output = new ThrowingWriteStream();
        var index = reader.Items.First(e => !e.IsDirectory).Index;

        var error = Assert.Throws<SevenZipException>(() => reader.Extract(index, output));

        Assert.That(error.InnerException, Is.TypeOf<IOException>().And.Message.EqualTo("write failed"));
    }

    #endregion

    #region Save(Stream)

    /// <summary>Save(Stream) で書き出した ZIP は、同じストリームから読み直せる。</summary>
    [Test]
    public void Writer_Save_ToStream_Roundtrip()
    {
        using var buffer = new MemoryStream();
        using (var writer = new ArchiveWriter(Format.Zip))
        {
            writer.Add(GetSource("Sample.txt"));
            writer.Save(buffer);
        }

        buffer.Position = 0;
        using var reader = new ArchiveReader(buffer);
        Assert.That(reader.Items.Select(e => e.FullName), Is.EqualTo(new[] { "Sample.txt" }));
    }

    /// <summary>Save(Stream) に VolumeSize を指定すると、NotSupportedException で拒否される。</summary>
    [Test]
    public void Writer_Save_ToStream_VolumeSizeIsNotSupported()
    {
        using var buffer = new MemoryStream();
        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { VolumeSize = 1024 });

        Assert.That(() => writer.Save(buffer), Throws.TypeOf<NotSupportedException>()
            .With.Message.EqualTo("VolumeSize is not supported for Stream output."));
    }

    /// <summary>Save(Stream) に AtomicSave を指定すると、NotSupportedException で拒否される。</summary>
    [Test]
    public void Writer_Save_ToStream_AtomicSaveIsNotSupported()
    {
        using var buffer = new MemoryStream();
        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { AtomicSave = true });

        Assert.That(() => writer.Save(buffer), Throws.TypeOf<NotSupportedException>()
            .With.Message.EqualTo("AtomicSave is not supported for Stream output."));
    }

    /// <summary>FlushToDisk の Flush が失敗すると、その例外が呼び出し元へ伝わる。</summary>
    [Test]
    public void Writer_Save_ToStream_FlushFailurePropagates()
    {
        using var buffer = new ThrowingFlushStream();
        using var writer = new ArchiveWriter(Format.Zip, new CompressionOption { FlushToDisk = true });

        Assert.That(() => writer.Save(buffer),
            Throws.TypeOf<IOException>().With.Message.EqualTo("flush failed"));
    }

    /// <summary>書き込みが失敗すると、元の例外が SevenZipException の InnerException に残る。</summary>
    [Test]
    public void Writer_Save_ToStream_WriteFailurePreservesOriginalException()
    {
        using var output = new ThrowingWriteStream();
        using var writer = new ArchiveWriter(Format.Zip);
        writer.Add(GetSource("Sample.txt"));

        var error = Assert.Throws<SevenZipException>(() => writer.Save(output));

        Assert.That(error.InnerException, Is.TypeOf<IOException>().And.Message.EqualTo("write failed"));
    }

    /// <summary>Add(Stream, name) で追加した仮想エントリは、読み直すと同じ内容になる。</summary>
    [Test]
    public void Writer_AddStream_RoundTrip()
    {
        var payload = Encoding.UTF8.GetBytes("hello stream entry");
        using var buffer = new MemoryStream();
        using (var writer = new ArchiveWriter(Format.Zip))
        using (var source = new MemoryStream(payload))
        {
            writer.Add(source, "virtual/file.txt");
            writer.Save(buffer);
        }

        buffer.Position = 0;
        using var reader = new ArchiveReader(buffer);
        using var extracted = new MemoryStream();
        reader.Extract(reader.Items.First(e => !e.IsDirectory).Index, extracted);

        Assert.That(extracted.ToArray(), Is.EqualTo(payload));
    }

    #endregion

    #region Update(Stream)

    /// <summary>Update(Stream, Stream) は、1 エントリを削除して 1 件を追加した結果を書き出す。</summary>
    [Test]
    public void Writer_Update_Stream_RemoveAndAdd()
    {
        using var input = new MemoryStream(File.ReadAllBytes(GetSource("Sample.zip")));
        using var output = new MemoryStream();
        using (var writer = new ArchiveWriter(Format.Zip))
        using (var added = new MemoryStream(Encoding.UTF8.GetBytes("new entry content")))
        {
            writer.Add(added, "new_stream_entry.txt");
            writer.Remove(@"Sample\Bar.txt");
            writer.Update(input, output);
        }

        output.Position = 0;
        using var reader = new ArchiveReader(output);
        Assert.That(reader.Items.Select(e => e.FullName), Is.EquivalentTo(
            new[] { "Sample", @"Sample\Bas.txt", @"Sample\Foo.txt", "new_stream_entry.txt" }));
    }

    /// <summary>同じ Stream への Update で最初の書き込みが失敗すると、その例外が呼び出し元へ伝わる。</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Writer_Update_SameStream_FirstWriteFailurePropagates(bool allowDestructive)
    {
        using var stream = new ThrowingWriteStream(File.ReadAllBytes(GetSource("Sample.zip")));
        using var writer = new ArchiveWriter(Format.Zip);

        Assert.That(() => writer.Update(stream, stream, renameMap: null,
            allowDestructiveOnWritebackFailure: allowDestructive),
            Throws.TypeOf<IOException>().With.Message.EqualTo("write failed"));
    }

    /// <summary>破壊的な書き戻しを許可しないと、最初の書き込みが失敗しても元のバイト列が残る。</summary>
    [Test]
    public void Writer_Update_SameStream_FirstWriteFailureKeepsTheOriginalBytes()
    {
        var original = File.ReadAllBytes(GetSource("Sample.zip"));
        using var stream = new ThrowingWriteStream(original);
        using var writer = new ArchiveWriter(Format.Zip);

        Assert.Catch<IOException>(() => writer.Update(stream, stream, renameMap: null,
            allowDestructiveOnWritebackFailure: false));

        Assert.That(stream.ToArray(), Is.EqualTo(original));
    }

    /// <summary>破壊的な書き戻しを許可すると、最初の書き込みが失敗したストリームは空になる。</summary>
    [Test]
    public void Writer_Update_SameStream_FirstWriteFailureEmptiesTheStreamWhenDestructive()
    {
        using var stream = new ThrowingWriteStream(File.ReadAllBytes(GetSource("Sample.zip")));
        using var writer = new ArchiveWriter(Format.Zip);

        Assert.Catch<IOException>(() => writer.Update(stream, stream, renameMap: null,
            allowDestructiveOnWritebackFailure: true));

        Assert.That(stream.ToArray(), Is.Empty);
    }

    /// <summary>同じ Stream への Update は、変更が無ければ元と同じエントリを書き戻す。</summary>
    [Test]
    public void Writer_Update_SameStream_RoundTrip()
    {
        using var stream = new MemoryStream(File.ReadAllBytes(GetSource("Sample.zip")));

        using (var writer = new ArchiveWriter(Format.Zip)) writer.Update(stream, stream);

        stream.Position = 0L;
        using var reader = new ArchiveReader(stream);
        Assert.That(reader.Items.Select(e => e.FullName), Is.EqualTo(SampleZipNames));
    }

    #endregion

    #region Options

    /// <summary>CustomParameters (cu=on, mt=1) を指定しても、ZIP が作成できる。</summary>
    [Test]
    public void CompressionOption_CustomParameters()
    {
        var dest = Get(nameof(CompressionOption_CustomParameters), "out.zip");
        var option = new CompressionOption
        {
            CustomParameters = new Dictionary<string, string>
            {
                { "cu", "on" },
                { "mt", "1" },
            }
        };

        using (var writer = new ArchiveWriter(Format.Zip, option))
        {
            writer.Add(GetSource("Sample.txt"));
            writer.Save(dest);
        }

        using var reader = new ArchiveReader(dest);
        Assert.That(reader.Items.Select(e => e.FullName), Is.EqualTo(new[] { "Sample.txt" }));
    }

    /// <summary>ArchiveOption.Encoding を指定しない場合は、既定で null になる。</summary>
    [Test]
    public void ArchiveOption_Default_HasNoEncoding()
    {
        Assert.That(new ArchiveOption().Encoding, Is.Null);
    }

    /// <summary>ArchiveOption.Encoding を指定しない場合は、従来どおり CodePage.Oem で動作する。</summary>
    [Test]
    public void ArchiveOption_Default_UsesTheOemCodePage()
    {
        Assert.That(new ArchiveOption().CodePage, Is.EqualTo(CodePage.Oem));
    }

    /// <summary>ArchiveOption.Encoding には、指定した Encoding が保持される。</summary>
    [Test]
    public void ArchiveOption_Encoding_KeepsTheAssignedEncoding()
    {
        Assert.That(new ArchiveOption { Encoding = Encoding.UTF8 }.Encoding, Is.SameAs(Encoding.UTF8));
    }

    /// <summary>UTF-8 の Encoding を指定しても、ASCII の名前だけの ZIP が破綻なく開ける。</summary>
    [Test]
    public void ArchiveReader_WithAUtf8Encoding_ReadsAnAsciiZip()
    {
        using var reader = new ArchiveReader(GetSource("Sample.zip"),
            new ArchiveOption { Encoding = Encoding.UTF8 });

        Assert.That(reader.Items.Select(e => e.FullName), Is.EqualTo(SampleZipNames));
    }

    /// <summary>IncludeEmptyDirectories = true では、子孫ファイルを持たないディレクトリもエントリになる。</summary>
    [Test]
    public void CompressionOption_IncludeEmptyDirectories_KeepsEmptyDirectories()
    {
        var root = Get(nameof(CompressionOption_IncludeEmptyDirectories_KeepsEmptyDirectories), "src");
        Io.CreateDirectory(Io.Combine(root, "empty_dir"));
        Io.CreateDirectory(Io.Combine(root, "has_file"));
        File.WriteAllText(Io.Combine(root, "has_file", "a.txt"), "hello");
        var dest = Get(nameof(CompressionOption_IncludeEmptyDirectories_KeepsEmptyDirectories), "out.zip");

        using (var writer = new ArchiveWriter(Format.Zip,
            new CompressionOption { IncludeEmptyDirectories = true }))
        {
            writer.Add(root, "src");
            writer.Save(dest);
        }

        using var reader = new ArchiveReader(dest);
        Assert.That(reader.Items.Select(e => e.FullName), Is.EquivalentTo(
            new[] { "src", @"src\empty_dir", @"src\has_file", @"src\has_file\a.txt" }));
    }

    #endregion

    #region Events

    /// <summary>FileCompressing / FileCompressed は、エントリごとに 1 回ずつ発火する。</summary>
    [Test]
    public void Writer_FileCompressed_EventFires()
    {
        var dest = Get(nameof(Writer_FileCompressed_EventFires), "out.zip");
        var started  = 0;
        var finished = 0;

        using (var writer = new ArchiveWriter(Format.Zip))
        {
            writer.FileCompressing += (_, _) => started++;
            writer.FileCompressed  += (_, _) => finished++;
            writer.Add(GetSource("Sample.txt"));
            writer.Save(dest);
        }

        Assert.That((started, finished), Is.EqualTo((1, 1)));
    }

    /// <summary>FileExtracting / FileExtracted は、エントリごとに 1 回ずつ発火する。</summary>
    [Test]
    public void Reader_FileExtracted_EventFires()
    {
        var dest = Get(nameof(Reader_FileExtracted_EventFires));
        var started  = 0;
        var finished = 0;

        using (var reader = new ArchiveReader(GetSource("Sample.zip")))
        {
            reader.FileExtracting += (_, _) => started++;
            reader.FileExtracted  += (_, _) => finished++;
            reader.Save(dest);
        }

        Assert.That((started, finished), Is.EqualTo((4, 4)));
    }

    #endregion

    #region Implementations

    /// <summary>Sample.zip のエントリ名 (ディレクトリを含む)。</summary>
    private static readonly string[] SampleZipNames =
        ["Sample", @"Sample\Bar.txt", @"Sample\Bas.txt", @"Sample\Foo.txt"];

    private sealed class ThrowingFlushStream : MemoryStream
    {
        public override void Flush() => throw new IOException("flush failed");
    }

    private sealed class ThrowingReadStream(byte[] buffer) : MemoryStream(buffer, writable: false)
    {
        public override int Read(byte[] buffer, int offset, int count) =>
            throw new IOException("read failed");

        public override int Read(Span<byte> buffer) => throw new IOException("read failed");
    }

    private sealed class ThrowingWriteStream : MemoryStream
    {
        public ThrowingWriteStream() { }

        public ThrowingWriteStream(byte[] buffer) : base(buffer, writable: true) { }

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new IOException("write failed");

        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("write failed");
    }

    #endregion
}
