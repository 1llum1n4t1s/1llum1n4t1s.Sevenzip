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
using Cube.Text.Extensions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
namespace Cube.FileSystem.SevenZip;

/// <summary>
/// アーカイブからファイルを展開するためのコールバック関数を提供する。
/// </summary>
/// <remarks>
/// IArchiveExtractCallback および ICryptoGetTextPassword を実装し、
/// 7-zip の Extract 操作に必要な全コールバックを処理する。
/// </remarks>
[GeneratedComClass]
internal partial class ExtractCallback : PasswordCallback, IArchiveExtractCallback
{
    #region Constructors

    /// <summary>
    /// 指定した引数で ExtractCallback クラスの新しいインスタンスを初期化する。
    /// </summary>
    /// <param name="src">ソースアーカイブのパス（パスワードコールバックに渡す）。</param>
    /// <param name="items">アーカイブ内の全エントリ（アーカイブ index で解決する）。</param>
    /// <param name="totalCount">展開対象の総アイテム数。</param>
    /// <param name="progress">進捗を報告するオブジェクト。</param>
    public ExtractCallback(string src, IReadOnlyList<ArchiveEntity> items, int totalCount,
        IProgress<Report> progress) :
        base(src, progress)
    {
        _items     = items;
        TotalCount = totalCount;
        TotalBytes = -1;
        Count      = 0;
        Bytes      = 0;
    }

    #endregion

    #region Properties

    /// <summary>
    /// 展開したアイテムを保存するディレクトリのパスを取得または設定する。
    /// </summary>
    public string Destination { get; init; } = string.Empty;

    /// <summary>
    /// 指定したファイルまたはディレクトリをフィルタリングするかどうかを判定する関数を
    /// 取得または設定する。
    /// </summary>
    /// <remarks>
    /// 戻り値が true のアイテムはスキップされる。null の場合はフィルタなし。
    /// </remarks>
    public Predicate<Entity> Filter { get; init; }

    /// <summary>
    /// インデックス毎に外部 Stream へ展開するマップを取得または設定する。
    /// </summary>
    /// <remarks>
    /// キーが <see cref="ArchiveEntity.Index"/> と一致するエントリは、
    /// <see cref="Destination"/> 配下にファイルを作成する代わりに対応する
    /// Stream へ直接書き込む（Stream 自体は呼び出し側で所有する）。
    /// </remarks>
    public IReadOnlyDictionary<int, System.IO.Stream> StreamOutputs { get; init; }

    /// <summary>
    /// 展開せずに検査だけを行う操作かどうかを取得または設定する。
    /// </summary>
    public bool IsTest { get; set; }

    /// <summary>
    /// ファイル展開開始時に呼び出されるイベントハンドラ。null の場合は発火しない。
    /// </summary>
    public Action<ArchiveFileEventArgs> OnFileStarted { get; init; }

    /// <summary>
    /// ファイル展開終了時に呼び出されるイベントハンドラ。null の場合は発火しない。
    /// </summary>
    public Action<ArchiveFileEventArgs> OnFileFinished { get; init; }

    #endregion

    #region IProgress

    /// <summary>
    /// 指定したアイテム群の展開完了時の総バイト数を設定する。
    /// </summary>
    /// <param name="bytes">総バイト数。</param>
    public int SetTotal(ulong bytes)
    {
        if (TotalBytes < 0) TotalBytes = (long)bytes;

        _hack = Math.Max((long)bytes - TotalBytes, 0);
        return Report(ProgressState.Prepare, Current());
    }

    /// <summary>
    /// 展開済みバイト数を設定する。
    /// </summary>
    /// <param name="bytes">処理済みバイト数を指すポインタ。null の場合は更新しない。</param>
    /// <returns>操作結果コード。</returns>
    /// <remarks>
    /// IInArchive.Extract を複数回呼ぶとフォーマットによって SetTotal と SetCompleted の
    /// 値が異なる場合がある。このメソッドはその差異を正規化する。
    /// </remarks>
    public int SetCompleted(IntPtr bytes)
    {
        if (bytes != IntPtr.Zero)
        {
            var value = Math.Max(Marshal.ReadInt64(bytes) - _hack, 0);
            Bytes = TotalBytes >= 0 ? Math.Min(value, TotalBytes) : value;
        }

        var now = Environment.TickCount64;
        if (now - _lastReportedTicks < ReportIntervalMs)
            return (int)SevenZipCode.Success;

        _lastReportedTicks = now;
        return Report(ProgressState.Progress, Current());
    }

    #endregion

    #region IArchiveExtractCallback

    /// <summary>
    /// 展開データの書き込み先ストリームを取得する。
    /// </summary>
    /// <param name="index">アーカイブ内のインデックス。</param>
    /// <param name="stream">出力ストリーム。スキップ/ディレクトリの場合は null。</param>
    /// <param name="mode">操作モード（Extract / Test / Skip）。</param>
    /// <returns>操作結果コード。</returns>
    public int GetStream(uint index, out ISequentialOutStream stream, AskMode mode)
    {
        var dest = default(ISequentialOutStream);
        try
        {
            return Run(() => {
                dest = NewStream(index, mode);
                return (int)SevenZipCode.Success;
            }, ProgressState.Start, Current);
        }
        finally
        {
            stream = dest;
        }
    }

    /// <summary>
    /// ファイル展開直前に呼び出される。
    /// </summary>
    /// <param name="mode">操作モード（Extract / Test / Skip）。</param>
    public int PrepareOperation(AskMode mode)
    {
        _mode = _skipCurrent ? AskMode.Skip : mode;
        if (_mode == AskMode.Skip) return (int)SevenZipCode.Success;

        var cancelled = FireFileEvent(OnFileStarted, Current(), Current()?.Index ?? -1);
        if (cancelled) return (int)SevenZipCode.Cancel;
        if (!IsTest && Current() is { } current) _pending.Add(current);

        return Report(ProgressState.Progress, Current());
    }

    /// <summary>
    /// 展開結果を設定する。
    /// </summary>
    /// <param name="code">操作結果コード。</param>
    public int SetOperationResult(SevenZipCode code)
    {
        var current = Current();

        var wrongPasswordData = code == SevenZipCode.DataError && PasswordTimes > 0 &&
                                current?.Encrypted == true;

        if (code == SevenZipCode.WrongPassword || wrongPasswordData)
        {
            (Password as PasswordQuery)?.Reset();
        }

        if (code == SevenZipCode.WrongPassword || wrongPasswordData)
        {
            return (int)SevenZipCode.WrongPassword;
        }
        if (_mode == AskMode.Skip)
        {
            _skipCurrent = false;
            return (int)SevenZipCode.Success;
        }

        try
        {
            if (_mode == AskMode.Extract && current is not null) Finalize(current);
            Count++;

            if (_mode == AskMode.Extract && current is not null)
            {
                _pending.Remove(current);
                var cancelled = FireFileEvent(OnFileFinished, current, current.Index);
                if (cancelled) return (int)SevenZipCode.Cancel;
            }

            return Report(code, null);
        }
        catch (Exception e) { return Report(code, e); }
    }

    #endregion

    #region Completion

    /// <summary>
    /// 開始イベントを発火したまま終わったエントリの終了イベントを 1 回ずつ発火する。
    /// </summary>
    /// <remarks>
    /// パスワード違いや、7z が Test モードで通知する伸長の失敗では、エントリごとの完了処理を
    /// 通らないため、展開処理から戻った後に補う。出力ファイルを開けるように Dispose の後で
    /// 呼び出す。元の失敗を隠さないように、ハンドラーの例外と中断要求では結果を変えない。
    /// </remarks>
    public void FinishPending()
    {
        ArchiveEntity[] pending = [.. _pending];
        _pending.Clear();

        foreach (var e in pending)
        {
            FireFileEvent(args =>
            {
                try { OnFileFinished?.Invoke(args); }
                catch (Exception error) when (!IsFatalException(error)) { }
            }, e, e.Index);
        }
    }

    #endregion

    #region Directory attributes

    /// <summary>
    /// 展開したディレクトリの日時と属性を、深い順に設定し直す。
    /// </summary>
    /// <returns>操作結果コード。失敗は <see cref="CallbackBase.Exceptions"/> に積む。</returns>
    /// <remarks>
    /// 子の作成で親の更新日時が変わるため、全エントリの展開が成功した後に呼ぶ。
    /// 子のパスは親より長いので、長い順に処理すれば子が先になる。
    /// </remarks>
    public int RestoreDirectoryAttributes()
    {
        foreach (var e in _directories.OrderByDescending(e => e.FullName.Length))
        {
            try { e.SetAttributes(Destination); }
            catch (Exception error) when (!IsFatalException(error))
            {
                PushException(error);
                return Report(error, e);
            }
        }
        return (int)SevenZipCode.Success;
    }

    #endregion

    #region IDisposable

    /// <summary>
    /// オブジェクトが使用するリソースを解放する。
    /// </summary>
    /// <param name="disposing">
    /// マネージドリソースとアンマネージドリソースの両方を解放する場合は true；
    /// アンマネージドリソースのみを解放する場合は false。
    /// </param>
    protected override void Dispose(bool disposing)
    {
        if (!disposing) return;

        try
        {
            Cleanup.RunAll("Multiple extraction streams failed to dispose.",
                [.. _streams.Values.Select(e => (Action)(() => e?.Dispose()))]);
        }
        finally { _streams.Clear(); }
    }

    #endregion

    #region Implementations

    /// <summary>
    /// 指定した引数からストリームを生成する。
    /// </summary>
    private ArchiveStreamWriter NewStream(uint index, AskMode mode)
    {
        if (index >= (uint)_items.Count) throw new ArgumentOutOfRangeException(nameof(index));
        var e = _items[(int)index];
        _current = e;
        _skipCurrent = false;

        if (mode != AskMode.Extract) return null;

        if (StreamOutputs is not null && StreamOutputs.TryGetValue(e.Index, out var external) && external is not null)
        {
            var w = new ArchiveStreamWriter(external, dispose: false, ErrorHandler);
            _streams.Add(e.Index, w);
            _streamOutputIndices.Add(e.Index);
            return w;
        }

        if (e.FullName.HasValue())
        {
            if (Filter?.Invoke(e) ?? false)
            {
                _skipCurrent = true;
                Skip(e);
            }
            else if (e.IsDirectory)
            {
                if (Destination.HasValue())
                {
                    e.CreateDirectory(Destination);
                    _directories.Add(e);
                }
            }
            else
            {
                if (!Destination.HasValue()) return null;

                var stream = FileSystemHelper.CreateExtractionFile(Destination, e.FullName);
                var dest   = new ArchiveStreamWriter(stream, dispose: true, ErrorHandler);
                _streams.Add(e.Index, dest);
                return dest;
            }
        }
        return null;
    }

    /// <summary>
    /// 指定したオブジェクトの後処理を実行する。
    /// </summary>
    private void Finalize(ArchiveEntity src)
    {
        if (src is null) return;

        var streamOutput = _streamOutputIndices.Contains(src.Index);

        if (_streams.TryGetValue(src.Index, out var obj))
        {
            obj?.Dispose();
            _ = _streams.Remove(src.Index);
        }

        if (streamOutput || !Destination.HasValue()) return;

        if (!src.FullName.HasValue()) return;

        src.SetAttributes(Destination);
    }

    /// <summary>
    /// 現在の対象アイテムのスキップ処理を実行する。
    /// </summary>
    private void Skip(ArchiveEntity src)
    {
        if (!src.IsDirectory) Count++;
    }

    /// <summary>
    /// 7-zip 操作結果コードと例外に基づいて進捗を報告する。
    /// </summary>
    private int Report(SevenZipCode code, Exception error)
    {
        var e = Current();
        if (code == SevenZipCode.Success && error is null) return Report(ProgressState.Success, e);

        var obj = error ?? new SevenZipException(code);
        if (error is not null || !HasExceptions) PushException(obj);
        return Report(obj, e);
    }

    /// <summary>
    /// 現在処理中のアーカイブエントリを返す。
    /// </summary>
    private ArchiveEntity Current() => _current;

    #endregion

    #region Fields
    private readonly IReadOnlyList<ArchiveEntity> _items;
    private ArchiveEntity _current;
    private readonly Dictionary<int, ArchiveStreamWriter> _streams = new();
    /// <summary>開始イベントを発火し、終了イベントが未発火のエントリ。</summary>
    private readonly HashSet<ArchiveEntity> _pending = [];
    /// <summary>展開したディレクトリ（展開完了後の属性再設定用）。</summary>
    private readonly List<ArchiveEntity> _directories = [];
    private readonly HashSet<int> _streamOutputIndices = new();
    private AskMode _mode = AskMode.Extract;
    private bool _skipCurrent;
    private long _hack;
    private long _lastReportedTicks;
    #endregion
}
