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

/// <summary>
/// ExtractCallback を、7z.dll の呼び出し順 (GetStream → PrepareOperation → SetOperationResult) で
/// 直接駆動して検証するテスト。エントリは、メモリ上に作った ZIP を ArchiveReader で開いて得る。
/// </summary>
[TestFixture]
internal class ExtractCallbackTest : FileFixture
{
    #region NewStream

    /// <summary>展開モードのファイルは、Destination の直下に作られる。</summary>
    [Test]
    public void AFileInExtractMode_IsCreatedUnderTheDestination()
    {
        var destination = Get(nameof(AFileInExtractMode_IsCreatedUnderTheDestination));
        using var fixture = new Fixture(destination);

        fixture.Extract("a.txt");

        Assert.That(fixture.Files(), Is.EqualTo(new[] { "a.txt" }));
    }

    /// <summary>入れ子のファイルは、親フォルダーごと作られる。</summary>
    [Test]
    public void ANestedFile_IsCreatedWithItsFolder()
    {
        var destination = Get(nameof(ANestedFile_IsCreatedWithItsFolder));
        using var fixture = new Fixture(destination);

        fixture.Extract("sub/b.txt");

        Assert.That(fixture.Files(), Is.EqualTo(new[] { Path.Combine("sub", "b.txt") }));
    }

    /// <summary>テストモードでは、ストリームを作らず、ファイルも作らない。</summary>
    [Test]
    public void AFileInTestMode_CreatesNothing()
    {
        var destination = Get(nameof(AFileInTestMode_CreatesNothing));
        using var fixture = new Fixture(destination);

        var (code, stream) = fixture.GetStream("a.txt", AskMode.Test);

        Assert.That((code, stream, fixture.Files()), Is.EqualTo(((int)SevenZipCode.Success, (object)null, Array.Empty<string>())));
    }

    /// <summary>Destination が空のファイルは、ストリームを作らない。</summary>
    [Test]
    public void AFileWithoutADestination_GetsNoStream()
    {
        using var fixture = new Fixture(string.Empty);

        var (code, stream) = fixture.GetStream("a.txt", AskMode.Extract);

        Assert.That((code, stream), Is.EqualTo(((int)SevenZipCode.Success, (object)null)));
    }

    /// <summary>Filter に一致したファイルは、ストリームを作らず、展開済みとして 1 件数える。</summary>
    [Test]
    public void AFilteredFile_GetsNoStreamAndIsCounted()
    {
        var destination = Get(nameof(AFilteredFile_GetsNoStreamAndIsCounted));
        using var fixture = new Fixture(destination, filter: e => e.FullName == "a.txt");

        var (code, stream) = fixture.GetStream("a.txt", AskMode.Extract);

        Assert.That((code, stream, fixture.Callback.Count, fixture.Files()),
            Is.EqualTo(((int)SevenZipCode.Success, (object)null, 1L, Array.Empty<string>())));
    }

    /// <summary>Filter に一致しないファイルは、数えない。</summary>
    [Test]
    public void AnUnfilteredFile_IsNotCountedByGetStream()
    {
        var destination = Get(nameof(AnUnfilteredFile_IsNotCountedByGetStream));
        using var fixture = new Fixture(destination, filter: e => e.FullName == "a.txt");

        fixture.GetStream("sub/b.txt", AskMode.Extract);

        Assert.That(fixture.Callback.Count, Is.EqualTo(0L));
    }

    /// <summary>StreamOutputs の外部 Stream が指定されたエントリは、ファイルを作らず、外部 Stream を使う。</summary>
    [Test]
    public void AnExternalStream_ReplacesTheFile()
    {
        var destination = Get(nameof(AnExternalStream_ReplacesTheFile));
        using var external = new MemoryStream();
        using var fixture = new Fixture(destination, outputs: i => new Dictionary<int, Stream> { [i("a.txt")] = external });

        var (code, stream) = fixture.GetStream("a.txt", AskMode.Extract);

        Assert.That((code, stream is not null, fixture.Files()),
            Is.EqualTo(((int)SevenZipCode.Success, true, Array.Empty<string>())));
    }

    /// <summary>外部 Stream が null のエントリは、通常どおり Destination にファイルを作る。</summary>
    [Test]
    public void ANullExternalStream_FallsBackToAFile()
    {
        var destination = Get(nameof(ANullExternalStream_FallsBackToAFile));
        using var fixture = new Fixture(destination, outputs: i => new Dictionary<int, Stream> { [i("a.txt")] = null });

        fixture.Extract("a.txt");

        Assert.That(fixture.Files(), Is.EqualTo(new[] { "a.txt" }));
    }

    /// <summary>存在しないインデックスは、中断して ArgumentOutOfRangeException を積む。</summary>
    [Test]
    public void AnUnknownIndex_IsCancelledWithAPushedException()
    {
        var destination = Get(nameof(AnUnknownIndex_IsCancelledWithAPushedException));
        using var fixture = new Fixture(destination);

        var code = fixture.Callback.GetStream(99, out _, AskMode.Extract);

        Assert.That((code, fixture.Callback.Exceptions.Select(e => e.GetType()).ToArray()),
            Is.EqualTo(((int)SevenZipCode.Cancel, new[] { typeof(ArgumentOutOfRangeException) })));
    }

    #endregion

    #region SetOperationResult

    /// <summary>成功した展開は、Success を返し、1 件数える。</summary>
    [Test]
    public void ASuccessfulExtraction_ReturnsSuccessAndIsCounted()
    {
        var destination = Get(nameof(ASuccessfulExtraction_ReturnsSuccessAndIsCounted));
        using var fixture = new Fixture(destination);

        var code = fixture.Extract("a.txt");

        Assert.That((code, fixture.Callback.Count), Is.EqualTo(((int)SevenZipCode.Success, 1L)));
    }

    /// <summary>成功した展開は、Start、Progress、Success の順に報告する。</summary>
    [Test]
    public void ASuccessfulExtraction_ReportsStartProgressSuccess()
    {
        var destination = Get(nameof(ASuccessfulExtraction_ReportsStartProgressSuccess));
        using var fixture = new Fixture(destination);

        fixture.Extract("a.txt");

        Assert.That(fixture.Progress.Reports.Select(e => e.State),
            Is.EqualTo(new[] { ProgressState.Start, ProgressState.Progress, ProgressState.Success }));
    }

    /// <summary>通常のエントリの DataError は、Cancel で返し、DataError の SevenZipException を積む。</summary>
    [Test]
    public void ADataErrorOnAPlainEntry_IsCancelledWithAPushedException()
    {
        var destination = Get(nameof(ADataErrorOnAPlainEntry_IsCancelledWithAPushedException));
        using var fixture = new Fixture(destination);

        var code = fixture.Extract("a.txt", SevenZipCode.DataError);

        Assert.That((code, fixture.Callback.Exceptions.OfType<SevenZipException>().Select(e => e.Code).ToArray()),
            Is.EqualTo(((int)SevenZipCode.Cancel, new[] { SevenZipCode.DataError })));
    }

    /// <summary>ストリーム側で捕捉済みの例外があれば、汎用の SevenZipException を重ねて積まない。</summary>
    [Test]
    public void ACapturedStreamError_IsNotCoveredByAGenericException()
    {
        var destination = Get(nameof(ACapturedStreamError_IsNotCoveredByAGenericException));
        using var fixture = new Fixture(destination);
        var captured = new IOException("disk");
        fixture.Callback.GetStream(fixture.IndexOf("a.txt"), out _, AskMode.Extract);
        fixture.Callback.PrepareOperation(AskMode.Extract);
        fixture.Callback.ErrorHandler(captured);

        fixture.Callback.SetOperationResult(SevenZipCode.DataError);

        Assert.That(fixture.Callback.Exceptions.ToArray(), Is.EqualTo(new Exception[] { captured }));
    }

    /// <summary>WrongPassword は、そのまま返す。</summary>
    [Test]
    public void WrongPassword_IsReturnedAsIs()
    {
        var destination = Get(nameof(WrongPassword_IsReturnedAsIs));
        using var fixture = new Fixture(destination);

        var code = fixture.Extract("a.txt", SevenZipCode.WrongPassword);

        Assert.That(code, Is.EqualTo((int)SevenZipCode.WrongPassword));
    }

    /// <summary>WrongPassword は、パスワードのキャッシュを捨て、次の要求でもう一度利用者へ尋ねる。</summary>
    [Test]
    public void WrongPassword_ResetsThePasswordCache()
    {
        var destination = Get(nameof(WrongPassword_ResetsThePasswordCache));
        var query = new CountingQuery();
        using var fixture = new Fixture(destination, password: new PasswordQuery(query));
        fixture.Callback.CryptoGetTextPassword(out _);
        fixture.Callback.CryptoGetTextPassword(out _);
        var before = query.Count;

        fixture.Extract("a.txt", SevenZipCode.WrongPassword);
        fixture.Callback.CryptoGetTextPassword(out _);

        Assert.That((before, query.Count), Is.EqualTo((1, 2)));
    }

    /// <summary>通常のエントリの DataError は、パスワードのキャッシュを捨てない。</summary>
    [Test]
    public void ADataErrorOnAPlainEntry_KeepsThePasswordCache()
    {
        var destination = Get(nameof(ADataErrorOnAPlainEntry_KeepsThePasswordCache));
        var query = new CountingQuery();
        using var fixture = new Fixture(destination, password: new PasswordQuery(query));
        fixture.Callback.CryptoGetTextPassword(out _);

        fixture.Extract("a.txt", SevenZipCode.DataError);
        fixture.Callback.CryptoGetTextPassword(out _);

        Assert.That(query.Count, Is.EqualTo(1));
    }

    /// <summary>Filter でスキップしたエントリの結果は、エラーコードでも Success を返し、数え直さない。</summary>
    [Test]
    public void ASkippedEntry_ReturnsSuccessWithoutCountingAgain()
    {
        var destination = Get(nameof(ASkippedEntry_ReturnsSuccessWithoutCountingAgain));
        using var fixture = new Fixture(destination, filter: e => e.FullName == "a.txt");

        var code = fixture.Extract("a.txt", SevenZipCode.DataError);

        Assert.That((code, fixture.Callback.Count), Is.EqualTo(((int)SevenZipCode.Success, 1L)));
    }

    /// <summary>エントリを解決する前の結果は、数えて Success を返す。</summary>
    [Test]
    public void AResultWithoutACurrentEntry_ReturnsSuccess()
    {
        var destination = Get(nameof(AResultWithoutACurrentEntry_ReturnsSuccess));
        using var fixture = new Fixture(destination);

        var code = fixture.Callback.SetOperationResult(SevenZipCode.Success);

        Assert.That((code, fixture.Callback.Count), Is.EqualTo(((int)SevenZipCode.Success, 1L)));
    }

    /// <summary>展開終了イベントが中断を要求したら、Cancel を返す。</summary>
    [Test]
    public void AFinishedHandlerThatCancels_ReturnsCancel()
    {
        var destination = Get(nameof(AFinishedHandlerThatCancels_ReturnsCancel));
        using var fixture = new Fixture(destination, finished: e => e.Cancel = true);

        var code = fixture.Extract("a.txt");

        Assert.That(code, Is.EqualTo((int)SevenZipCode.Cancel));
    }

    /// <summary>展開終了イベントは、数えた後の Count を受け取る。</summary>
    [Test]
    public void AFinishedHandler_ReceivesTheCount()
    {
        var destination = Get(nameof(AFinishedHandler_ReceivesTheCount));
        var counts = new List<long>();
        using var fixture = new Fixture(destination, finished: e => counts.Add(e.Count));

        fixture.Extract("a.txt");

        Assert.That(counts, Is.EqualTo(new[] { 1L }));
    }

    /// <summary>展開開始イベントが中断を要求したら、PrepareOperation は Cancel を返す。</summary>
    [Test]
    public void AStartedHandlerThatCancels_CancelsPrepareOperation()
    {
        var destination = Get(nameof(AStartedHandlerThatCancels_CancelsPrepareOperation));
        using var fixture = new Fixture(destination, started: e => e.Cancel = true);
        fixture.Callback.GetStream(fixture.IndexOf("a.txt"), out _, AskMode.Extract);

        var code = fixture.Callback.PrepareOperation(AskMode.Extract);

        Assert.That(code, Is.EqualTo((int)SevenZipCode.Cancel));
    }

    /// <summary>Filter でスキップしたエントリでは、展開開始イベントを発火しない。</summary>
    [Test]
    public void ASkippedEntry_DoesNotFireTheStartedHandler()
    {
        var destination = Get(nameof(ASkippedEntry_DoesNotFireTheStartedHandler));
        var fired = new List<int>();
        using var fixture = new Fixture(destination, filter: e => e.FullName == "a.txt", started: e => fired.Add(e.Index));
        fixture.Callback.GetStream(fixture.IndexOf("a.txt"), out _, AskMode.Extract);

        fixture.Callback.PrepareOperation(AskMode.Extract);

        Assert.That(fired, Is.Empty);
    }

    /// <summary>誤パスワードで終わったエントリの終了イベントは、処理後に 1 回だけ発火し、結果を変えない。</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void WrongPassword_FiresTheFinishedHandlerOnceWithoutChangingTheResult(bool throws)
    {
        var destination = Get(nameof(WrongPassword_FiresTheFinishedHandlerOnceWithoutChangingTheResult), $"{throws}");
        var fired = new List<int>();
        using var fixture = new Fixture(destination, finished: e =>
        {
            fired.Add(e.Index);
            if (throws) throw new InvalidOperationException();
            e.Cancel = true;
        });

        var code = fixture.Extract("a.txt", SevenZipCode.WrongPassword);
        fixture.Callback.FinishPending();
        fixture.Callback.FinishPending();

        Assert.That((code, fired, fixture.Callback.HasExceptions),
            Is.EqualTo(((int)SevenZipCode.WrongPassword, new List<int> { (int)fixture.IndexOf("a.txt") }, false)));
    }

    /// <summary>SetTotal を呼ばない形式でも、SetCompleted の値がそのまま Bytes になる。</summary>
    [Test]
    public unsafe void SetCompletedWithoutSetTotal_KeepsTheByteCount()
    {
        var destination = Get(nameof(SetCompletedWithoutSetTotal_KeepsTheByteCount));
        using var fixture = new Fixture(destination);
        var completed = 100L;

        fixture.Callback.SetCompleted((IntPtr)(&completed));

        Assert.That((fixture.Callback.Bytes, fixture.Callback.TotalBytes), Is.EqualTo((100L, -1L)));
    }

    #endregion

    #region Dispose

    /// <summary>Dispose は、展開中のファイルを閉じて、他から開けるようにする。</summary>
    [Test]
    public void Dispose_ReleasesTheOutputFiles()
    {
        var destination = Get(nameof(Dispose_ReleasesTheOutputFiles));
        var fixture = new Fixture(destination);
        fixture.GetStream("a.txt", AskMode.Extract);
        fixture.Callback.Dispose();

        using var reopened = new FileStream(Path.Combine(destination, "a.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.That(reopened.Length, Is.EqualTo(0L));
        fixture.Dispose();
    }

    /// <summary>Dispose は、呼び出し側が所有する外部 Stream を閉じない。</summary>
    [Test]
    public void Dispose_DoesNotCloseAnExternalStream()
    {
        var destination = Get(nameof(Dispose_DoesNotCloseAnExternalStream));
        using var external = new MemoryStream();
        var fixture = new Fixture(destination, outputs: i => new Dictionary<int, Stream> { [i("a.txt")] = external });
        fixture.GetStream("a.txt", AskMode.Extract);

        fixture.Callback.Dispose();

        Assert.That(external.CanWrite, Is.True);
        fixture.Dispose();
    }

    #endregion

    #region Helpers

    /// <summary>a.txt と sub/b.txt を持つ ZIP を開き、ExtractCallback を組み立てる。</summary>
    private sealed class Fixture : IDisposable
    {
        public Fixture(
            string destination,
            Predicate<Entity> filter = null,
            Func<Func<string, int>, IReadOnlyDictionary<int, Stream>> outputs = null,
            Action<ArchiveFileEventArgs> started = null,
            Action<ArchiveFileEventArgs> finished = null,
            PasswordQuery password = null)
        {
            using var archive = new MemoryStream();
            using (var writer = new ArchiveWriter(Format.Zip))
            {
                foreach (var name in new[] { "a.txt", "sub/b.txt" })
                {
                    using var input = new MemoryStream(Encoding.UTF8.GetBytes(name));
                    writer.Add(input, name);
                }
                writer.Save(archive);
            }

            _reader = new ArchiveReader(new MemoryStream(archive.ToArray()));
            Progress = new RecordingProgress();
            Callback = new ExtractCallback(string.Empty, _reader.Items, _reader.Items.Count, Progress)
            {
                Destination    = destination,
                Filter         = filter,
                StreamOutputs  = outputs?.Invoke(name => (int)IndexOf(name)),
                OnFileStarted  = started,
                OnFileFinished = finished,
                Password       = password,
            };
            _destination = destination;
        }

        public ExtractCallback Callback { get; }

        public RecordingProgress Progress { get; }

        public uint IndexOf(string name) => (uint)_reader.Items.Single(e => e.FullName.Replace('\\', '/') == name).Index;

        public (int Code, ISequentialOutStream Stream) GetStream(string name, AskMode mode)
        {
            var code = Callback.GetStream(IndexOf(name), out var stream, mode);
            return (code, stream);
        }

        /// <summary>7z.dll と同じ順 (GetStream → PrepareOperation → SetOperationResult) で 1 件展開する。</summary>
        public int Extract(string name, SevenZipCode result = SevenZipCode.Success)
        {
            Callback.GetStream(IndexOf(name), out _, AskMode.Extract);
            Callback.PrepareOperation(AskMode.Extract);
            return Callback.SetOperationResult(result);
        }

        /// <summary>Destination 以下のファイルを、相対パスの昇順で返す。</summary>
        public string[] Files() => !Directory.Exists(_destination) ? [] :
            [.. Directory.GetFiles(_destination, "*", SearchOption.AllDirectories)
                .Select(e => Path.GetRelativePath(_destination, e)).Order()];

        public void Dispose()
        {
            try { Callback.Dispose(); }
            finally { _reader.Dispose(); }
        }

        private readonly ArchiveReader _reader;
        private readonly string _destination;
    }

    /// <summary>要求の回数を数え、固定のパスワードを返す IQuery。</summary>
    private sealed class CountingQuery : IQuery<string>
    {
        public int Count { get; private set; }

        public void Request(QueryMessage<string, string> e)
        {
            Count++;
            e.Value  = "password";
            e.Cancel = false;
        }
    }

    #endregion
}
