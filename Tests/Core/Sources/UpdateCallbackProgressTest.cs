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
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Cube.FileSystem.SevenZip.Tests;

/* ------------------------------------------------------------------------- */
///
/// UpdateCallbackProgressTest
///
/// <summary>
/// UpdateCallback の SetCompleted（進捗集計）を検証するテスト。
/// </summary>
///
/// <remarks>
/// 7-zip の completeValue は SetTotal と同尺度のグローバル累積値だが、マルチスレッド
/// 圧縮ではスレッド間の読み取りレースで直前より小さい値がまれに届く。
/// 旧実装はこの後退を「ファイル切替によるリセット」と誤認して直前値を累積加算し、
/// 大規模アーカイブで進捗が早期に 100% へ張り付く原因になっていた
/// （実測: 528k ファイル / 60GB の ZIP で 23.7% 過剰計上 → 9.2 分間 100% 表示のまま）。
/// テスト名は AGENTS.md が参照しているため、改名しない。
/// 入力ファイルは、テストごとに %TEMP% へ作って隔離する（速度は予算内）。
/// </remarks>
///
/* ------------------------------------------------------------------------- */
[TestFixture]
internal class UpdateCallbackProgressTest
{
    #region SetUp / TearDown

    [TearDown]
    public void DeleteSources()
    {
        foreach (var path in _sources) File.Delete(path);
        _sources.Clear();
    }

    #endregion

    #region TotalBytes

    /// <summary>総バイト数は、入力ファイルの長さの合計になる。</summary>
    [Test]
    public void TotalBytes_IsTheSumOfTheSourceLengths()
    {
        var items = new List<RawEntity> { new(CreateSource(1000, 0), "a.bin"), new(CreateSource(24, 1), "b.bin") };

        using var cb = new UpdateCallback(items, new SilentProgress());

        Assert.That(cb.TotalBytes, Is.EqualTo(1024L));
    }

    #endregion

    #region SetCompleted

    /// <summary>
    /// 非単調な completeValue 列（マルチスレッド圧縮の読み取りレースを模擬）でも、
    /// Bytes は単調最大値になり、過剰計上されない。
    /// </summary>
    /// <remarks>
    /// 旧実装 (リセット検出 + 累積加算) は、後退 (400→350, 500→480) のたびに直前値を
    /// 加算し、400 + 500 + 900 = 1800 → clamp 1000 (100%) と過剰計上していた。
    /// </remarks>
    [Test]
    public void SetCompleted_NonMonotonic_DoesNotOvercount()
    {
        using var cb = CreateCallback(1000);
        var actual = new List<long>();

        foreach (var value in new long[] { 100, 400, 350, 500, 480, 900 })
        {
            SetCompleted(cb, value);
            actual.Add(cb.Bytes);
        }

        Assert.That(actual, Is.EqualTo(new List<long> { 100, 400, 400, 500, 500, 900 }));
    }

    /// <summary>
    /// completeValue が TotalBytes を超えた場合（complexity 尺度のヘッダ定数等）は、
    /// Bytes が TotalBytes で頭打ちになる。
    /// </summary>
    [Test]
    public void SetCompleted_ExceedsTotal_ClampsToTotalBytes()
    {
        using var cb = CreateCallback(1000);

        SetCompleted(cb, 1080L); // ヘッダ定数込みで僅かに超過

        Assert.That(cb.Bytes, Is.EqualTo(1000L));
    }

    /// <summary>
    /// SetCompleted の並行呼び出し（ZIP Ultra 等のマルチスレッド圧縮を模擬）でも、
    /// どのスレッドから見ても Bytes が後退せず、最終的に単調最大値へ収束する。
    /// </summary>
    /// <remarks>
    /// 値の少ない 1 回の並行呼び出しでは、更新が lock 外へ出ていても競合が顕在化しない。
    /// 各スレッドが後退（遅れた値）を混ぜた単調増加列を大量に投入し、呼び出しごとに
    /// 自分が観測した Bytes が直前の観測値より小さくならないことを確かめる。
    /// </remarks>
    [Test, CancelAfter(60_000)]
    public void SetCompleted_ConcurrentCalls_RemainsMonotonicMax()
    {
        const int threads = 8;
        const int rounds  = 100_000;
        const int total   = 1_000_000;

        using var cb = CreateCallback(total);
        var gate        = new Barrier(threads);
        var regressions = 0;
        var maximums    = new long[threads];

        var tasks = Enumerable.Range(0, threads).Select(t => Task.Factory.StartNew(() =>
        {
            var p = Marshal.AllocHGlobal(sizeof(long));
            try
            {
                var random   = new Random(t);
                var previous = 0L;
                if (!gate.SignalAndWait(TimeSpan.FromSeconds(30))) return;

                for (var i = 0; i < rounds; i++)
                {
                    // 基準値は単調増加し、そこから最大 5000 遅れた値（読み取りレースの後退）を混ぜる。
                    var value = Math.Max(0L, (long)i * (total / rounds) - random.Next(0, 5000));
                    if (value > maximums[t]) maximums[t] = value;

                    Marshal.WriteInt64(p, value);
                    _ = cb.SetCompleted(p);

                    var observed = cb.Bytes;
                    if (observed < previous) Interlocked.Increment(ref regressions);
                    previous = observed;
                }
            }
            finally { Marshal.FreeHGlobal(p); }
        }, TaskCreationOptions.LongRunning)).ToArray();

        Task.WaitAll(tasks);

        Assert.That(regressions, Is.Zero);
        Assert.That(cb.Bytes, Is.EqualTo(Math.Min(maximums.Max(), (long)total)));
    }

    #endregion

    #region SetOperationResult

    /// <summary>
    /// GetStream(k) と SetOperationResult が別スレッドから届いても、FileCompressed が
    /// 最後に開いたエントリ k (Index と Target の組) で発火する。
    /// </summary>
    /// <remarks>
    /// 7-Zip は GetStream / SetOperationResult を「GetStream(k) → SetOperationResult(k) →
    /// GetStream(k+1)」の順に直列化して呼ぶが、呼び出しスレッドは対にならない
    /// (7z の LZMA2 ブロック MT では k の終了が k+1 を開くスレッドから届く)。
    /// 旧実装は処理中インデックスを ThreadLocal に持っていたため、別スレッドから届いた
    /// SetOperationResult が未設定 (-1 → Target=null) や数件前のエントリを報告していた。
    /// 呼び出し順は 7-Zip と同じ直列のまま、スレッドだけを毎回切り替えて再現する。
    /// </remarks>
    [Test]
    public void SetOperationResult_FromOtherThread_UsesLastOpenedEntry()
    {
        const int count = 6;
        var items = Enumerable.Range(0, count)
            .Select(i => new RawEntity(CreateSource(1, i), $"{i}.bin"))
            .ToList();
        var finished = new List<(int Index, string Name)>();
        using var cb = new UpdateCallback(items, new SilentProgress())
        {
            OnFileFinished = e => finished.Add((e.Index, (e.Target as RawEntity)?.RelativeName)),
        };
        var opened = new List<int>();
        var completed = new List<int>();

        for (var k = 0; k < count; k++)
        {
            var index = k;
            // 専用スレッドで実行し、スレッドプールの同一スレッド再利用で
            // 「たまたま同じスレッド」になることを避ける。
            RunOnNewThread(() => opened.Add(cb.GetStream((uint)index, out _)));
            RunOnNewThread(() => completed.Add(cb.SetOperationResult(SevenZipCode.Success)));
        }

        Assert.That(finished, Is.EqualTo(Enumerable.Range(0, count).Select(i => (i, $"{i}.bin")).ToList()));
        Assert.That(opened, Is.EqualTo(Enumerable.Repeat(0, count).ToList()));
        Assert.That(completed, Is.EqualTo(Enumerable.Repeat(0, count).ToList()));
    }

    #endregion

    #region Helpers

    /// <summary>%TEMP% に指定した長さの入力ファイルを作る。後始末は TearDown で行う。</summary>
    private string CreateSource(int length, int number)
    {
        var path = Path.Combine(
            Path.GetTempPath(), $"UpdateCallbackProgressTest_{Guid.NewGuid():N}_{number}.bin");
        File.WriteAllBytes(path, new byte[length].Select(_ => (byte)number).ToArray());
        _sources.Add(path);
        return path;
    }

    private UpdateCallback CreateCallback(int length) => new(
        new List<RawEntity> { new(CreateSource(length, 0), "a.bin") },
        new SilentProgress())
    {
        Destination = string.Empty,
        Password    = string.Empty,
    };

    /// <summary>7-Zip と同じく、completeValue を指すポインタを渡して SetCompleted を呼ぶ。</summary>
    private static void SetCompleted(UpdateCallback callback, long value)
    {
        var p = Marshal.AllocHGlobal(sizeof(long));
        try
        {
            Marshal.WriteInt64(p, value);
            _ = callback.SetCompleted(p);
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    /// <summary>指定した処理を新しいスレッドで実行し、完了を待つ。スレッド内の例外は呼び出し元へ再送出する。</summary>
    private static void RunOnNewThread(Action action)
    {
        Exception error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception e) { error = e; }
        });
        thread.Start();
        thread.Join();
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }

    /// <summary>進捗報告を破棄する IProgress 実装。</summary>
    private sealed class SilentProgress : IProgress<Report>
    {
        public void Report(Report value) { }
    }

    private readonly List<string> _sources = [];

    #endregion
}
