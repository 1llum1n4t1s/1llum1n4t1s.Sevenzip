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
using System.Collections.Generic;
using NUnit.Framework;

namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// Cleanup (本処理と後始末の両方を実行して失敗を集約する部品) を検証するテスト。
/// ディスクにも 7z.dll にも触れない。
/// </summary>
[TestFixture]
internal class CleanupTest
{
    #region Run

    /// <summary>本処理も後始末も成功すれば、例外は出ず、本処理、後始末の順に実行される。</summary>
    [Test]
    public void Run_BothSucceed_RunsActionThenCleanup()
    {
        var log = new List<string>();

        Cleanup.Run(() => log.Add("action"), () => log.Add("cleanup"));

        Assert.That(log, Is.EqualTo(new[] { "action", "cleanup" }));
    }

    /// <summary>本処理だけが失敗すれば、その例外がそのまま投げられる。</summary>
    [Test]
    public void Run_OnlyActionFails_ThrowsTheActionError()
    {
        var error = new InvalidOperationException("action");

        Assert.That(() => Cleanup.Run(() => throw error, () => { }), Throws.Exception.SameAs(error));
    }

    /// <summary>本処理だけが失敗しても、後始末は実行される。</summary>
    [Test]
    public void Run_OnlyActionFails_StillRunsCleanup()
    {
        var cleaned = false;

        Assert.Catch(() => Cleanup.Run(() => throw new InvalidOperationException(), () => cleaned = true));

        Assert.That(cleaned, Is.True);
    }

    /// <summary>後始末だけが失敗すれば、その例外がそのまま投げられる。</summary>
    [Test]
    public void Run_OnlyCleanupFails_ThrowsTheCleanupError()
    {
        var error = new IndexOutOfRangeException("cleanup");

        Assert.That(() => Cleanup.Run(() => { }, () => throw error), Throws.Exception.SameAs(error));
    }

    /// <summary>両方が失敗すれば、本処理、後始末の順に両方の例外を持つ AggregateException になる。</summary>
    [Test]
    public void Run_BothFail_ThrowsBothErrorsInOrder()
    {
        var action = new InvalidOperationException("action");
        var cleanup = new IndexOutOfRangeException("cleanup");

        var aggregate = Assert.Throws<AggregateException>(
            () => Cleanup.Run(() => throw action, () => throw cleanup));

        Assert.That(aggregate.InnerExceptions, Is.EqualTo(new Exception[] { action, cleanup }));
    }

    #endregion

    #region DisposeBoth

    /// <summary>どちらも成功すれば、先に first、次に second が破棄される。</summary>
    [Test]
    public void DisposeBoth_BothSucceed_DisposesFirstThenSecond()
    {
        var log = new List<string>();

        Cleanup.DisposeBoth(new Probe("first", log), new Probe("second", log));

        Assert.That(log, Is.EqualTo(new[] { "first", "second" }));
    }

    /// <summary>null は無視され、もう一方だけが破棄される。</summary>
    [Test]
    public void DisposeBoth_FirstIsNull_DisposesOnlySecond()
    {
        var log = new List<string>();

        Cleanup.DisposeBoth(null, new Probe("second", log));

        Assert.That(log, Is.EqualTo(new[] { "second" }));
    }

    /// <summary>first だけが失敗すれば、その例外がそのまま投げられる。</summary>
    [Test]
    public void DisposeBoth_OnlyFirstFails_ThrowsTheFirstError()
    {
        var error = new InvalidOperationException("first");

        Assert.That(() => Cleanup.DisposeBoth(new Probe("first", [], error), new Probe("second", [])),
            Throws.Exception.SameAs(error));
    }

    /// <summary>first が失敗しても、second は破棄される。</summary>
    [Test]
    public void DisposeBoth_OnlyFirstFails_StillDisposesSecond()
    {
        var log = new List<string>();

        Assert.Catch(() => Cleanup.DisposeBoth(
            new Probe("first", log, new InvalidOperationException()), new Probe("second", log)));

        Assert.That(log, Is.EqualTo(new[] { "first", "second" }));
    }

    /// <summary>second だけが失敗すれば、その例外がそのまま投げられる。</summary>
    [Test]
    public void DisposeBoth_OnlySecondFails_ThrowsTheSecondError()
    {
        var error = new IndexOutOfRangeException("second");

        Assert.That(() => Cleanup.DisposeBoth(new Probe("first", []), new Probe("second", [], error)),
            Throws.Exception.SameAs(error));
    }

    /// <summary>両方が失敗すれば、first、second の順に両方の例外を持つ AggregateException になる。</summary>
    [Test]
    public void DisposeBoth_BothFail_ThrowsBothErrorsInOrder()
    {
        var first = new InvalidOperationException("first");
        var second = new IndexOutOfRangeException("second");

        var aggregate = Assert.Throws<AggregateException>(
            () => Cleanup.DisposeBoth(new Probe("first", [], first), new Probe("second", [], second)));

        Assert.That(aggregate.InnerExceptions, Is.EqualTo(new Exception[] { first, second }));
    }

    #endregion

    #region RunAll

    /// <summary>後始末が無ければ、何も起きない。</summary>
    [Test]
    public void RunAll_NoActions_DoesNothing()
    {
        Assert.That(() => Cleanup.RunAll("message"), Throws.Nothing);
    }

    /// <summary>全て成功すれば、与えた順に実行される。</summary>
    [Test]
    public void RunAll_AllSucceed_RunsInOrder()
    {
        var log = new List<string>();

        Cleanup.RunAll("message", () => log.Add("a"), () => log.Add("b"), () => log.Add("c"));

        Assert.That(log, Is.EqualTo(new[] { "a", "b", "c" }));
    }

    /// <summary>1 件だけ失敗すれば、その例外がそのまま投げられる。</summary>
    [Test]
    public void RunAll_OneFails_ThrowsThatError()
    {
        var error = new InvalidOperationException("b");

        Assert.That(() => Cleanup.RunAll("message", () => { }, () => throw error, () => { }),
            Throws.Exception.SameAs(error));
    }

    /// <summary>途中の後始末が失敗しても、後続の後始末は実行される。</summary>
    [Test]
    public void RunAll_OneFails_StillRunsTheRest()
    {
        var log = new List<string>();

        Assert.Catch(() => Cleanup.RunAll("message",
            () => log.Add("a"), () => throw new InvalidOperationException(), () => log.Add("c")));

        Assert.That(log, Is.EqualTo(new[] { "a", "c" }));
    }

    /// <summary>複数が失敗すれば、実行順に全ての例外を持つ AggregateException になる。</summary>
    [Test]
    public void RunAll_SeveralFail_ThrowsAllErrorsInOrder()
    {
        var first = new InvalidOperationException("a");
        var third = new IndexOutOfRangeException("c");

        var aggregate = Assert.Throws<AggregateException>(() => Cleanup.RunAll("message",
            () => throw first, () => { }, () => throw third));

        Assert.That(aggregate.InnerExceptions, Is.EqualTo(new Exception[] { first, third }));
    }

    /// <summary>複数が失敗したときの AggregateException には、呼び出し側のメッセージが付く。</summary>
    [Test]
    public void RunAll_SeveralFail_UsesTheGivenMessage()
    {
        var aggregate = Assert.Throws<AggregateException>(() => Cleanup.RunAll("given message",
            () => throw new InvalidOperationException(), () => throw new InvalidOperationException()));

        Assert.That(aggregate.Message, Does.StartWith("given message"));
    }

    #endregion

    #region Helpers

    /// <summary>破棄の記録と失敗の注入ができる IDisposable。</summary>
    private sealed class Probe(string name, List<string> log, Exception failure = null) : IDisposable
    {
        public void Dispose()
        {
            log.Add(name);
            if (failure is not null) throw failure;
        }
    }

    #endregion
}
