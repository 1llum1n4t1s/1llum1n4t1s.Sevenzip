#pragma warning disable CS0618
using Cube.Collections;
using Cube.Tasks.Extensions;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// Cube.Core の汎用部品 (Timeout、通知、NumericStringComparer) を検証する。
/// </summary>
[TestFixture]
internal class CoreUtilityTest
{
    #region Timeout

    /// <summary>時間内に失敗したタスクの例外は、Timeout を通して伝わる。</summary>
    [Test]
    public void AFailedTask_PropagatesThroughTimeout()
    {
        var src = Task.FromException(new InvalidOperationException("failed"));

        Assert.ThrowsAsync<InvalidOperationException>(() => src.Timeout(TimeSpan.FromSeconds(10)));
    }

    /// <summary>キャンセルされたタスクは、Timeout を通してもキャンセルになる。</summary>
    [Test]
    public void ACanceledTask_PropagatesThroughTimeout()
    {
        var src = Task.FromCanceled(new CancellationToken(true));

        Assert.ThrowsAsync<TaskCanceledException>(() => src.Timeout(TimeSpan.FromSeconds(10)));
    }

    #endregion

    #region Notifications

    /// <summary>通知の実行前に購読を解除しても、PropertyChanged の通知は失敗しない。</summary>
    [Test]
    public void UnsubscribingBeforeADelayedPropertyChanged_DoesNotFail()
    {
        var dispatcher = new DeferredDispatcher();
        using var src = new Observable(dispatcher);
        PropertyChangedEventHandler handler = (_, _) => { };

        src.PropertyChanged += handler;
        src.Refresh("Name");
        src.PropertyChanged -= handler;

        Assert.That(dispatcher.Run, Throws.Nothing);
    }

    /// <summary>通知の実行前に購読を解除しても、CollectionChanged の通知は失敗しない。</summary>
    [Test]
    public void UnsubscribingBeforeADelayedCollectionChanged_DoesNotFail()
    {
        var dispatcher = new DeferredDispatcher();
        using var src = new ObservableList(dispatcher);
        NotifyCollectionChangedEventHandler handler = (_, _) => { };

        src.CollectionChanged += handler;
        src.Reset();
        src.CollectionChanged -= handler;

        Assert.That(dispatcher.Run, Throws.Nothing);
    }

    #endregion

    #region NumericStringComparer

    /// <summary>数字列の直後の文字も比較する。</summary>
    [TestCase("1a", "1b", -1)]
    [TestCase("1", "1a", -1)]
    [TestCase("a1b", "a1", 1)]
    [TestCase("a2", "a10", -1)]
    [TestCase("a10b", "a10b", 0)]
    public void TheCharacterAfterDigits_IsCompared(string x, string y, int expected)
    {
        var src = new NumericStringComparer();

        Assert.That(Math.Sign(src.Compare(x, y)), Is.EqualTo(expected));
        Assert.That(Math.Sign(src.Compare(y, x)), Is.EqualTo(-expected));
    }

    #endregion

    #region Helpers

    private sealed class DeferredDispatcher : Dispatcher
    {
        private readonly List<Action> _actions = [];
        public override void Invoke(Action action) => _actions.Add(action);
        public void Run() { foreach (var e in _actions) e(); }
    }

    private sealed class Observable(Dispatcher dispatcher) : ObservableBase(dispatcher)
    {
        protected override void Dispose(bool disposing) { }
    }

    private sealed class ObservableList(Dispatcher dispatcher) : ObservableCollectionBase<int>(dispatcher)
    {
        public void Reset() => OnCollectionChanged(new(NotifyCollectionChangedAction.Reset));
        public override IEnumerator<int> GetEnumerator() { yield break; }
        protected override void Dispose(bool disposing) { }
    }

    #endregion
}
