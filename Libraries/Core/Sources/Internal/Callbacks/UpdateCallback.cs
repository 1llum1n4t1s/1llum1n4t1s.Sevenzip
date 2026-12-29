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
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
namespace Cube.FileSystem.SevenZip;

/// <summary>
/// アーカイブ作成（新規・更新）のコールバック関数を表す。
/// </summary>
/// <remarks>
/// IArchiveUpdateCallback、ICryptoGetTextPassword、ICryptoGetTextPassword2 を実装し、
/// 7-zip の UpdateItems 操作に必要な全コールバックを処理する。
///
/// 2つのモードで動作する：
/// - 新規作成モード（<see cref="_plan"/> が null）: 全アイテムを新規として扱う。
/// - 更新モード（<see cref="_plan"/> が非 null）: UpdatePlan に基づいて Keep/Replace/Add を処理する。
/// </remarks>
[GeneratedComClass]
internal sealed partial class UpdateCallback : CallbackBase, IArchiveUpdateCallback,
    ICryptoGetTextPassword, ICryptoGetTextPassword2
{
    #region Constructors

    /// <summary>
    /// 指定した引数で UpdateCallback クラスの新しいインスタンスを初期化する（新規作成モード）。
    /// </summary>
    /// <param name="items">圧縮するファイルのリスト。</param>
    /// <param name="progress">進捗を報告するオブジェクト。</param>
    public UpdateCallback(IList<RawEntity> items, IProgress<Report> progress) : base(progress)
    {
        _items = items;
        TotalCount = items.Count;
        TotalBytes = items.Sum(e => e.Length);
        _completedCount = items.Count(HasNoData);
    }

    /// <summary>
    /// 既存アーカイブの更新用コンストラクタ（更新モード）。
    /// UpdatePlan に基づき既存アイテムの保持・置換・新規追加を行う。
    /// </summary>
    /// <param name="items">新規/置換アイテムのリスト。</param>
    /// <param name="plan">更新プラン（Keep/Replace/Add のマッピング情報）。</param>
    /// <param name="existingBytes">保持アイテムの合計バイト数（進捗報告用）。</param>
    /// <param name="progress">進捗を報告するオブジェクト。</param>
    public UpdateCallback(IList<RawEntity> items, UpdatePlan plan, long existingBytes, IProgress<Report> progress) : base(progress)
    {
        _items = items;
        _plan  = plan;
        TotalCount = plan.TotalCount;
        TotalBytes = items.Sum(e => e.Length) + existingBytes;
        _completedCount = plan.Entries.Count(e => e.NewItemIndex < 0 || HasNoData(items[e.NewItemIndex]));
    }

    #endregion

    #region Properties

    /// <summary>
    /// 更新元の既存アーカイブ (更新モードのみ) を取得または設定する。
    /// </summary>
    /// <remarks>
    /// rename エントリの Path 以外のプロパティを元エントリから返すために使う。
    /// 所有権は持たない (解放は ArchiveWriter.UpdateCore の後始末が行う)。
    /// null の場合、rename エントリの Path 以外のプロパティは空値を返す。
    /// </remarks>
    public IInArchive Source { get; init; }

    /// <summary>
    /// アーカイブに設定するパスワードを取得または設定する。
    /// </summary>
    /// <remarks>
    /// null または空文字の場合はパスワードなしのアーカイブを作成する。
    /// </remarks>
    public string Password { get; init; }

    /// <summary>
    /// 更新元アーカイブの読み取りパスワードを取得または設定する。
    /// </summary>
    public string SourcePassword { get; init; }

    /// <summary>
    /// 破棄時に削除できなかった一時コピー用フォルダーを取得する。削除できた場合は null。
    /// </summary>
    public string UndeletedDirectory { get; private set; }

    /// <summary>
    /// ファイル圧縮開始時に呼び出されるイベントハンドラ。null の場合は発火しない。
    /// </summary>
    public Action<ArchiveFileEventArgs> OnFileStarted { get; init; }

    /// <summary>
    /// ファイル圧縮終了時に呼び出されるイベントハンドラ。null の場合は発火しない。
    /// </summary>
    public Action<ArchiveFileEventArgs> OnFileFinished { get; init; }

    #endregion

    #region IProgress

    /// <summary>
    /// ターゲットファイルの総バイト数を通知する。
    /// </summary>
    /// <param name="bytes">総バイト数（7-zip からの通知値、実際には使用しない）。</param>
    /// <returns>操作結果コード。</returns>
    /// <remarks>
    /// TotalBytes はコンストラクタでアイテムから計算済みのため、
    /// 7-zip からの通知値は無視する。
    /// </remarks>
    public int SetTotal(ulong bytes)
    {
        return Report(ProgressState.Prepare, Current());
    }

    /// <summary>
    /// アーカイブ済みバイト数を通知する。
    /// </summary>
    /// <param name="bytes">処理済みバイト数を指すポインタ。null の場合は 0 として扱う。</param>
    /// <returns>操作結果コード。</returns>
    /// <remarks>
    /// 7-zip の completeValue は SetTotal と同尺度のグローバル累積値（アーカイブ全体の
    /// 絶対進捗位置）であり、ファイル毎にリセットされない（7-Zip 公式コンソール UI も
    /// _percent.Completed への絶対代入で解釈している）。ZIP 等のマルチスレッド圧縮では
    /// スレッド間の読み取りレースにより直前より小さい値がまれに届くため、単調最大値のみを
    /// 採用して UI の進捗後退を防ぐ。
    ///
    /// 旧実装の「ファイル毎リセット検出」（値の減少を検出するたびに直前値を累積加算）は、
    /// この後退をファイル切替と誤認してグローバル累積値を二重加算し、大規模アーカイブで
    /// 進捗が実処理の半ばで 100% に張り付く原因だった（実測: 528k ファイル / 60GB の ZIP
    /// 圧縮 22 分中、16 回の後退 → 23.7% 過剰計上 → 残り 9.2 分が 100% 表示のまま）。
    /// </remarks>
    public int SetCompleted(IntPtr bytes)
    {
        var value = bytes != IntPtr.Zero ? Marshal.ReadInt64(bytes) : 0L;

        lock (_completedLock)
        {
            if (value > _maxCompletedBytes) _maxCompletedBytes = value;

            Bytes = TotalBytes > 0 && _maxCompletedBytes > TotalBytes ? TotalBytes : _maxCompletedBytes;
        }

        var now = Environment.TickCount64;
        if (now - _lastReportedTicks < ReportIntervalMs)
            return (int)SevenZipCode.Success;

        _lastReportedTicks = now;
        return Report(ProgressState.Progress, Current());
    }

    #endregion

    #region IArchiveUpdateCallback

    /// <summary>
    /// 更新アイテムの情報を取得する。
    /// </summary>
    /// <param name="index">アイテムのインデックス（7-zip の UpdateItems インデックス空間）。</param>
    /// <param name="newdata">1 = 新しいデータが必要；0 = 既存データをコピー。</param>
    /// <param name="newprop">1 = 新しいプロパティが必要；0 = 既存プロパティをコピー。</param>
    /// <param name="indexInArchive">既存アーカイブ内の元インデックス；新規の場合は uint.MaxValue。</param>
    /// <returns>操作結果コード。</returns>
    public int GetUpdateItemInfo(uint index, ref int newdata, ref int newprop, ref uint indexInArchive)
    {
        if (_plan is not null)
        {
            var entry = _plan.Entries[index];
            if (entry.IsNewOrReplaced)
            {
                newdata = 1;
                newprop = 1;
                indexInArchive = entry.OriginalIndex;
            }
            else if (entry.RenameTo is not null)
            {
                newdata = 0;
                newprop = 1;
                indexInArchive = entry.OriginalIndex;
            }
            else
            {
                newdata = 0;
                newprop = 0;
                indexInArchive = entry.OriginalIndex;
            }
        }
        else
        {
            newdata = 1;
            newprop = 1;
            indexInArchive = uint.MaxValue;
        }

        var i = ResolveItemIndex(index);
        var e = (i >= 0 && i < _items.Count) ? _items[i] : null;

        if (UpdateItemProgress(index))
            return Report(ProgressState.Prepare, e);

        return (int)SevenZipCode.Success;
    }

    /// <summary>
    /// 指定した引数に応じたプロパティ情報を取得する。
    /// </summary>
    /// <param name="index">対象ファイルのインデックス（7-zip の UpdateItems インデックス空間）。</param>
    /// <param name="pid">取得するプロパティ ID。</param>
    /// <param name="value">指定したプロパティの値（out パラメータ）。</param>
    /// <returns>操作結果コード。</returns>
    public int GetProperty(uint index, ItemPropId pid, ref PropVariant value)
    {
        if (_plan is not null && index < _plan.Entries.Length)
        {
            var entry = _plan.Entries[index];
            if (!entry.IsNewOrReplaced && entry.RenameTo is not null)
            {
                if (pid == ItemPropId.Path)
                {
                    value.Set(entry.RenameTo);
                    return (int)SevenZipCode.Success;
                }

                return GetSourceProperty(entry.OriginalIndex, pid, ref value);
            }
        }

        var i = ResolveItemIndex(index);
        if (i < 0)
        {
            value.Clear();
            return (int)SevenZipCode.Success;
        }

        var src = (i >= 0 && i < _items.Count) ? _items[i] : null;
        if (src is null) return (int)SevenZipCode.Unavailable;

        var indexChanged = UpdateItemProgress(index);

        switch (pid)
        {
            case ItemPropId.Path:
                value.Set(src.RelativeName);
                break;
            case ItemPropId.Attributes:
                value.Set((uint)src.Attributes);
                break;
            case ItemPropId.IsDirectory:
                value.Set(src.IsDirectory);
                break;
            case ItemPropId.IsAnti:
                value.Set(false);
                break;
            case ItemPropId.CreationTime:
                value.Set(src.CreationTime);
                break;
            case ItemPropId.LastAccessTime:
                value.Set(src.LastAccessTime);
                break;
            case ItemPropId.LastWriteTime:
                value.Set(src.LastWriteTime);
                break;
            case ItemPropId.Size:
                value.Set((ulong)src.Length);
                break;
            case ItemPropId.Comment:
                if (src.Comment is not null) value.Set(src.Comment);
                else value.Clear();
                break;
            default:
                value.Clear();
                break;
        }

        if (indexChanged)
        {
            return Report(ProgressState.Prepare, src);
        }

        return (int)SevenZipCode.Success;
    }

    /// <summary>
    /// 指定した引数に応じたストリームを取得する。
    /// </summary>
    /// <param name="index">対象ファイルのインデックス（7-zip の UpdateItems インデックス空間）。</param>
    /// <param name="stream">読み取りストリーム（保持アイテムまたはディレクトリの場合は null）。</param>
    /// <returns>操作結果コード。</returns>
    public int GetStream(uint index, out ISequentialInStream stream)
    {
        var resolved = ResolveItemIndex(index);

        Volatile.Write(ref _openedIndex, resolved);

        if (resolved < 0)
        {
            _opened = true;
            Count = _completedCount;
            stream = null;
            return (int)SevenZipCode.Success;
        }

        var dest = default(ISequentialInStream);
        var src  = Current(resolved);
        _opened = true;
        Count = _completedCount;

        if (FireFileEvent(OnFileStarted, src, resolved))
        {
            stream = null;
            return (int)SevenZipCode.Cancel;
        }
        lock (_stateLock) _pending.Add(resolved);

        try
        {
            return Run(() => {
                try { dest = Open(src); }
                catch (Exception e) when (!IsFatalException(e))
                {
                    if (Complete(resolved)) FireFileEvent(OnFileFinished, src, resolved);
                    throw;
                }
                return (int)SevenZipCode.Success;
            }, ProgressState.Start, src);
        }
        finally
        {
            stream = dest;
        }
    }

    /// <summary>
    /// 操作結果を設定する。
    /// </summary>
    /// <param name="code">操作結果コード。</param>
    /// <returns>操作結果コード。</returns>
    public int SetOperationResult(SevenZipCode code)
    {
        var index = Volatile.Read(ref _openedIndex);
        var current = Current(index);

        if (current is not null && index != _countedIndex && !HasNoData(current))
        {
            _countedIndex = index;
            _completedCount = Math.Min(TotalCount, _completedCount + 1);
            Count = _completedCount;
        }

        if (Complete(index) && FireFileEvent(OnFileFinished, current, index))
            return (int)SevenZipCode.Cancel;

        if (code == SevenZipCode.Success) return Report(ProgressState.Success, current);

        var error = new SevenZipException(code);
        if (!HasExceptions) PushException(error);
        return Report(error, current);
    }

    #endregion

    #region Methods

    /// <summary>
    /// 圧縮が失敗で終わった後、FileCompressed が未発火のエントリについて 1 回ずつ発火する。
    /// </summary>
    /// <remarks>
    /// 元の失敗を隠さないように、ハンドラーの例外は積まない。
    /// </remarks>
    public void FinishPending()
    {
        int[] pending;
        lock (_stateLock)
        {
            pending = [.. _pending];
            _pending.Clear();
        }

        Action<ArchiveFileEventArgs> handler = e =>
        {
            try { OnFileFinished?.Invoke(e); }
            catch (Exception ex) when (!IsFatalException(ex)) { }
        };
        foreach (var index in pending) FireFileEvent(handler, Current(index), index);
    }

    #endregion

    #region ICryptoGetTextPassword

    /// <summary>
    /// 更新元アーカイブの再圧縮で使う読み取りパスワードを取得する。
    /// </summary>
    /// <param name="password">パスワード文字列。</param>
    /// <returns>パスワードがない場合は E_NOTIMPL。</returns>
    /// <remarks>
    /// 暗号化されたソリッドブロックを組み直す場合に 7-Zip から呼ばれる。
    /// <see cref="SourcePassword"/> がなければ <see cref="Password"/> を返す。
    /// </remarks>
    public int CryptoGetTextPassword(out string password)
    {
        password = SourcePassword.HasValue() ? SourcePassword : Password;
        return password.HasValue() ? (int)SevenZipCode.Success : NotImplemented;
    }

    #endregion

    #region ICryptoGetTextPassword2

    /// <summary>
    /// 圧縮ファイルに設定するパスワードを取得する。
    /// </summary>
    /// <param name="enabled">パスワードが有効な場合は 1；無効な場合は 0。</param>
    /// <param name="password">パスワード文字列。</param>
    /// <returns>操作結果コード。</returns>
    public int CryptoGetTextPassword2(ref int enabled, out string password)
    {
        enabled  = Password.HasValue() ? 1 : 0;
        password = Password;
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
        ArchiveStreamReader[] streams;
        string tempDir;
        lock (_stateLock)
        {
            streams = [.. _streams];
            _streams.Clear();
            tempDir = _tempDir;
            _tempDir = null;
        }

        List<Exception> errors = null;
        if (disposing)
        {
            foreach (var stream in streams)
            {
                try { stream.Dispose(); }
                catch (Exception e) { (errors ??= []).Add(e); }
            }
        }

        if (disposing)
        {
            if (tempDir is not null && Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); }
                catch (Exception e)
                {
                    UndeletedDirectory = tempDir;
                    (errors ??= []).Add(e);
                }
            }
        }
        else
        {
            try
            {
                if (tempDir is not null && Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
            catch { }
        }

        if (errors is { Count: 1 }) ExceptionDispatchInfo.Capture(errors[0]).Throw();
        if (errors is { Count: > 1 }) throw new AggregateException("Multiple resources failed to dispose.", errors);
    }

    #endregion

    #region Implementations

    /// <summary>
    /// 指定したエンティティのファイルを開いて読み取りストリームを返す。
    /// ファイルが他プロセスにロックされている場合は一時コピーを作成して開く。
    /// </summary>
    private ArchiveStreamReader Open(Entity src)
    {
        if (!src.Exists || src.IsDirectory) return null;

        Stream stream;
        try
        {
            stream = InputFile.OpenVerified(src.FullName, null);
        }
        catch (IOException ex) when (FileSystemHelper.IsFileLocked(ex))
        {
            var tempPath = CopyLockedFile(src.FullName);
            stream = File.OpenRead(tempPath);
        }

        var dest = new ArchiveStreamReader(stream, dispose: true, ErrorHandler);
        lock (_stateLock) _streams.Add(dest);
        return dest;
    }

    /// <summary>
    /// ロック中のファイルを一時ディレクトリにコピーし、コピー先パスを返す。
    /// FileShare.ReadWrite で開くことでロック中でも読み取れる。
    /// </summary>
    private string CopyLockedFile(string sourcePath)
    {
        string tempDir;
        lock (_stateLock)
        {
            if (_tempDir is null)
            {
                var candidate = Path.Combine(Path.GetTempPath(), $"SevenZip_{Guid.NewGuid():N}");
                Directory.CreateDirectory(candidate);

                var dirInfo = new DirectoryInfo(candidate);
                if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException(
                        $"Refusing to use reparse point as temp directory: '{dirInfo.FullName}'. " +
                        $"This may indicate a symlink attack on the shared %TEMP% directory.");
                }

                _tempDir = candidate;
            }
            tempDir = _tempDir;
        }

        var tempFileName = InputFile.ToTempName(Path.GetFileName(sourcePath));
        var tempPath = Path.Combine(tempDir, tempFileName);

        const int bufferSize = FileSystemHelper.DefaultBufferSize;
        using var src = InputFile.OpenVerified(sourcePath, FileShare.ReadWrite | FileShare.Delete);
        using var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write,
            FileShare.None, bufferSize: bufferSize);

        var srcLength = src.Length;
        if (srcLength > 0)
        {
            dst.SetLength(srcLength);
            src.CopyTo(dst, bufferSize);
            if (dst.Position != srcLength)
                dst.SetLength(dst.Position);
        }

        return tempPath;
    }

    /// <summary>
    /// rename エントリの Path 以外のプロパティを、更新元アーカイブの該当エントリから取得する。
    /// </summary>
    /// <param name="originalIndex">更新元アーカイブ内のインデックス。</param>
    /// <param name="pid">取得するプロパティ ID。</param>
    /// <param name="value">取得した値 (所有権は呼び出し元の 7-Zip へ移る)。</param>
    /// <returns>操作結果コード。</returns>
    /// <remarks>
    /// <para>
    /// 7-Zip の UpdateItems は項目情報 (GetUpdateItemInfo / GetProperty) を圧縮開始前に
    /// 呼び出し元スレッドで順に収集するため、ここで更新元ハンドラーへ再入しても
    /// 圧縮ワーカーとは競合しない (本家 UI の CArchiveUpdateCallback も同じ再入を行う)。
    /// </para>
    /// <para>
    /// 生成 COM ラッパーの <see cref="IInArchive.GetProperty"/> は失敗 HRESULT を例外に変換する。
    /// COM 境界へ例外を漏らさず、<see cref="CallbackBase.PushException"/> で積んでから
    /// エラーコードを返す (積まないと ThrowIfError がキャンセル扱いに化かす)。
    /// </para>
    /// </remarks>
    private int GetSourceProperty(uint originalIndex, ItemPropId pid, ref PropVariant value)
    {
        if (Source is null)
        {
            value.Clear();
            return (int)SevenZipCode.Success;
        }

        try
        {
            Source.GetProperty(originalIndex, pid, ref value);
            return (int)SevenZipCode.Success;
        }
        catch (Exception e) when (!IsFatalException(e))
        {
            PushException(e);
            return e is SevenZipException se ? (int)se.Code : (int)SevenZipCode.UnknownError;
        }
    }

    /// <summary>
    /// 最後に開いた (GetStream した) エンティティを返す。
    /// </summary>
    /// <remarks>
    /// SetCompleted はマルチスレッド圧縮で並行に呼ばれるため、<see cref="_openedIndex"/> は
    /// Volatile で読む。自分が解決したインデックスを持っている呼び出し元は
    /// <see cref="Current(int)"/> を使う (読み直すと次の GetStream の値を拾いうる)。
    /// </remarks>
    private RawEntity Current()
    {
        return Current(Volatile.Read(ref _openedIndex));
    }

    /// <summary>
    /// 指定したインデックスのエンティティを返す。範囲外の場合は null を返す。
    /// </summary>
    private RawEntity Current(int index) =>
        (index >= 0 && index < _items.Count) ? _items[index] : null;

    /// <summary>
    /// 7-zip コールバックインデックスを <see cref="_items"/> 内のインデックスに変換する。
    /// </summary>
    /// <param name="index">7-zip の UpdateItems インデックス空間のインデックス。</param>
    /// <returns>
    /// _items 内のインデックス；
    /// 保持アイテム（新しいデータ不要）の場合は -1。
    /// </returns>
    /// <remarks>
    /// 新規作成モード（_plan が null）ではインデックスをそのまま返す。
    /// 更新モードでは UpdatePlan を参照してマッピングを行う。
    /// </remarks>
    private int ResolveItemIndex(uint index)
    {
        if (_plan is null) return (int)index;
        return _plan.Entries[index].NewItemIndex;
    }

    /// <summary>
    /// アイテムインデックスが変化した場合に進捗カウンタを更新する。
    /// </summary>
    /// <param name="index">現在の 7-zip コールバックインデックス。</param>
    /// <returns>インデックスが変化した場合は true；変化なしの場合は false。</returns>
    private bool UpdateItemProgress(uint index)
    {
        var i = (int)index;
        if (_processedItemIndex != i)
        {
            _processedItemIndex = i;
            if (!_opened) Count = i + 1;
            return true;
        }
        return false;
    }

    /// <summary>
    /// 指定したエントリを FileCompressed の発火待ちから外す。待っていた場合は true。
    /// </summary>
    private bool Complete(int index)
    {
        lock (_stateLock) return _pending.Remove(index);
    }

    /// <summary>
    /// 7-Zip が圧縮対象のデータを持たないものとして扱うアイテムかどうかを返す。
    /// </summary>
    private static bool HasNoData(RawEntity src) => src.IsDirectory || src.Length == 0;

    #endregion

    #region Fields
    private const int NotImplemented = unchecked((int)0x80004001);
    private long _completedCount;
    private readonly HashSet<int> _pending = [];
    private int _countedIndex = -1;
    private bool _opened;
    private readonly List<ArchiveStreamReader> _streams = [];

    private readonly IList<RawEntity> _items;
    private readonly UpdatePlan _plan;
    private int _openedIndex = -1;
    private string _tempDir;
    private int _processedItemIndex = -1;
    private long _maxCompletedBytes;
    private readonly Lock _completedLock = new();
    private readonly Lock _stateLock = new();
    private long _lastReportedTicks;
    #endregion
}
