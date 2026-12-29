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
using System.Linq;
namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// CallbackBase.Run を、7z.dll を使わず fake の IProgress で検証するテスト。
/// Run は 7-Zip へ返すコードと、COM 境界を越えさせない例外の扱いを決める。
/// </summary>
[TestFixture]
internal class CallbackBaseTest
{
    private static readonly RawEntity Target = new("dummy", "a.txt");

    #region Success

    /// <summary>関数が成功したら、その戻り値を 7-Zip へ返す。</summary>
    [Test]
    public void ASuccessfulFunction_ReturnsItsCode()
    {
        var callback = new CallbackProbe(new RecordingProgress());

        var actual = callback.RunFunc(() => (int)SevenZipCode.DataError, ProgressState.Progress, Target);

        Assert.That(actual, Is.EqualTo((int)SevenZipCode.DataError));
    }

    /// <summary>関数が成功したら、指定した状態と対象を 1 回だけ報告する。</summary>
    [Test]
    public void ASuccessfulFunction_ReportsTheStateAndTheTarget()
    {
        var progress = new RecordingProgress();
        var callback = new CallbackProbe(progress);

        callback.RunFunc(() => 0, ProgressState.Start, Target);

        Assert.That(progress.Reports.Select(e => (e.State, e.Target)), Is.EqualTo(new[]
        {
            (ProgressState.Start, (Entity)Target),
        }));
    }

    /// <summary>報告先が Cancel を立てたら、関数の戻り値より Cancel を優先する。</summary>
    [Test]
    public void ACancellingAggregator_ReturnsCancel()
    {
        var callback = new CallbackProbe(new RecordingProgress { Handler = e => e.Cancel = true });

        var actual = callback.RunFunc(() => 0, ProgressState.Progress, Target);

        Assert.That(actual, Is.EqualTo((int)SevenZipCode.Cancel));
    }

    /// <summary>報告先が無ければ、関数の戻り値を返す。</summary>
    [Test]
    public void WithoutAnAggregator_ReturnsTheFunctionCode()
    {
        var callback = new CallbackProbe();

        var actual = callback.RunFunc(() => (int)SevenZipCode.DataError, ProgressState.Progress, Target);

        Assert.That(actual, Is.EqualTo((int)SevenZipCode.DataError));
    }

    /// <summary>報告先が無くても、Failed の状態は Cancel を返す。</summary>
    [Test]
    public void WithoutAnAggregator_AFailedStateReturnsCancel()
    {
        var callback = new CallbackProbe();

        var actual = callback.RunFunc(() => 0, ProgressState.Failed, Target);

        Assert.That(actual, Is.EqualTo((int)SevenZipCode.Cancel));
    }

    #endregion

    #region Failure

    /// <summary>関数が例外を投げたら、例外を Exceptions へ積み、再送出しない。</summary>
    [Test]
    public void AThrowingFunction_PushesTheException()
    {
        var error = new InvalidOperationException("boom");
        var callback = new CallbackProbe(new RecordingProgress());

        callback.RunFunc(() => throw error, ProgressState.Start, Target);

        Assert.That(callback.Exceptions, Is.EqualTo(new[] { error }));
    }

    /// <summary>関数が例外を投げ、報告先がある場合は、Failed と例外と対象を報告する。</summary>
    [Test]
    public void AThrowingFunction_ReportsFailedWithTheExceptionAndTheTarget()
    {
        var error = new InvalidOperationException("boom");
        var progress = new RecordingProgress();
        var callback = new CallbackProbe(progress);

        callback.RunFunc(() => throw error, ProgressState.Start, Target);

        Assert.That(progress.Reports.Select(e => (e.State, e.Exception, e.Target)), Is.EqualTo(new[]
        {
            (ProgressState.Failed, (Exception)error, (Entity)Target),
        }));
    }

    /// <summary>関数が例外を投げ、報告先がある場合は、Failed が立てた Cancel を返す。</summary>
    [Test]
    public void AThrowingFunction_WithAnAggregator_ReturnsCancel()
    {
        var callback = new CallbackProbe(new RecordingProgress());

        var actual = callback.RunFunc(() => throw new InvalidOperationException(), ProgressState.Start, Target);

        Assert.That(actual, Is.EqualTo((int)SevenZipCode.Cancel));
    }

    /// <summary>関数が例外を投げ、報告先が Cancel を下げたら、Success を返して処理を続ける。</summary>
    [Test]
    public void AThrowingFunction_WithAnAggregatorThatClearsCancel_ReturnsSuccess()
    {
        var callback = new CallbackProbe(new RecordingProgress { Handler = e => e.Cancel = false });

        var actual = callback.RunFunc(() => throw new InvalidOperationException(), ProgressState.Start, Target);

        Assert.That(actual, Is.EqualTo((int)SevenZipCode.Success));
    }

    /// <summary>関数が SevenZipException を投げ、報告先が無ければ、その Code を返す。</summary>
    [Test]
    public void ASevenZipException_WithoutAnAggregator_ReturnsItsCode()
    {
        var callback = new CallbackProbe();

        var actual = callback.RunFunc(
            () => throw new SevenZipException(SevenZipCode.CrcError), ProgressState.Start, Target);

        Assert.That(actual, Is.EqualTo((int)SevenZipCode.CrcError));
    }

    /// <summary>関数が他の例外を投げ、報告先が無ければ、UnknownError を返す。</summary>
    [Test]
    public void AnotherException_WithoutAnAggregator_ReturnsUnknownError()
    {
        var callback = new CallbackProbe();

        var actual = callback.RunFunc(() => throw new InvalidOperationException(), ProgressState.Start, Target);

        Assert.That(actual, Is.EqualTo((int)SevenZipCode.UnknownError));
    }

    /// <summary>致命的な例外 (OutOfMemoryException) は握り潰さず呼び出し元へ伝え、Exceptions へ積まない。</summary>
    [Test]
    public void AFatalException_IsNotPushed()
    {
        var callback = new CallbackProbe(new RecordingProgress());
        Assert.Throws<OutOfMemoryException>(
            () => callback.RunFunc(() => throw new OutOfMemoryException(), ProgressState.Start, Target));

        Assert.That(callback.Exceptions, Is.Empty);
    }

    /// <summary>失敗の報告で報告先が例外を投げても、先に積んだ元の例外を保ち、Cancel を返す。</summary>
    [Test]
    public void AThrowingAggregatorOnFailed_KeepsTheOriginalException()
    {
        var error = new InvalidOperationException("boom");
        var callback = new CallbackProbe(new RecordingProgress { Handler = _ => throw new IOException("report") });

        var code = callback.RunFunc(() => throw error, ProgressState.Start, Target);

        Assert.That((code, callback.Exceptions.ToArray()),
            Is.EqualTo(((int)SevenZipCode.Cancel, new Exception[] { error })));
    }

    #endregion
}
