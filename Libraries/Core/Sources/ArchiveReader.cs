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
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
namespace Cube.FileSystem.SevenZip;

///
/// ArchiveReader
///
/// <summary>
/// Provides functionality to extract an archived file.
/// </summary>
///
public sealed class ArchiveReader : DisposableBase
{
    #region Constructors

    ///
    /// ArchiveReader
    ///
    /// <summary>
    /// Initializes a new instance of the ArchiveReader class with
    /// the specified path.
    /// </summary>
    ///
    /// <param name="src">Path of the archive.</param>
    ///
    public ArchiveReader(string src) : this(src, string.Empty) { }

    ///
    /// ArchiveReader
    ///
    /// <summary>
    /// Initializes a new instance of the ArchiveReader class with
    /// the specified arguments.
    /// </summary>
    ///
    /// <param name="src">Path of the archive.</param>
    /// <param name="password">Password of the archive.</param>
    ///
    public ArchiveReader(string src, string password) : this(src, password, new()) { }

    ///
    /// ArchiveReader
    ///
    /// <summary>
    /// Initializes a new instance of the ArchiveReader class with
    /// the specified arguments.
    /// </summary>
    ///
    /// <param name="src">Path of the archive.</param>
    /// <param name="password">Query object to get password.</param>
    ///
    public ArchiveReader(string src, IQuery<string> password) : this(src, password, new()) { }

    ///
    /// ArchiveReader
    ///
    /// <summary>
    /// Initializes a new instance of the ArchiveReader class with
    /// the specified arguments.
    /// </summary>
    ///
    /// <param name="src">Path of the archive.</param>
    /// <param name="options">Options to extract the archive.</param>
    ///
    public ArchiveReader(string src, ArchiveOption options) : this(src, string.Empty, options) { }

    ///
    /// ArchiveReader
    ///
    /// <summary>
    /// Initializes a new instance of the ArchiveReader class with
    /// the specified arguments.
    /// </summary>
    ///
    /// <param name="src">Path of the archive.</param>
    /// <param name="password">Password of the archive.</param>
    /// <param name="options">Options to extract the archive.</param>
    ///
    public ArchiveReader(string src, string password, ArchiveOption options) :
        this(FormatFactory.From(src), OpenPath(src), src, new(password), options, dispose: true) { }

    ///
    /// ArchiveReader
    ///
    /// <summary>
    /// Initializes a new instance of the ArchiveReader class with
    /// the specified arguments.
    /// </summary>
    ///
    /// <param name="src">Path of the archive.</param>
    /// <param name="password">Query object to get password.</param>
    /// <param name="options">Options to extract the archive.</param>
    ///
    public ArchiveReader(string src, IQuery<string> password, ArchiveOption options) :
        this(FormatFactory.From(src), OpenPath(src), src, new(password), options, dispose: true) { }

    ///
    /// ArchiveReader
    ///
    /// <summary>
    /// Stream ベースで ArchiveReader クラスの新しいインスタンスを初期化する。
    /// フォーマットはストリーム先頭のシグネチャから自動判定する。
    /// </summary>
    ///
    /// <param name="src">アーカイブを読み取るシーク可能な Stream。</param>
    /// <param name="leaveOpen">
    /// true の場合、オブジェクト破棄時に <paramref name="src"/> を Dispose しない
    /// （呼び出し側が所有権を保持する）。既定値は true。
    /// </param>
    /// <param name="sourceHint">
    /// <see cref="Source"/> プロパティに設定する任意のヒント文字列。
    /// 分割書庫では追加ボリュームを解決するため、先頭ボリュームのローカルパスが必須。
    /// URL 等は単一ボリュームの識別子としてのみ使用できる。省略時は空文字。
    /// </param>
    ///
    public ArchiveReader(Stream src, bool leaveOpen = true, string sourceHint = null) :
        this(src, string.Empty, new(), leaveOpen, sourceHint) { }

    ///
    /// ArchiveReader
    ///
    /// <summary>
    /// Stream ベースで ArchiveReader クラスの新しいインスタンスを初期化する。
    /// </summary>
    ///
    /// <param name="src">アーカイブを読み取るシーク可能な Stream。</param>
    /// <param name="password">アーカイブのパスワード。</param>
    /// <param name="leaveOpen">Stream の所有権を保持するかどうか。</param>
    /// <param name="sourceHint">
    /// <see cref="Source"/> プロパティに設定する任意のヒント文字列。
    /// 分割書庫では追加ボリュームを解決するため、先頭ボリュームのローカルパスが必須。
    /// URL 等は単一ボリュームの識別子としてのみ使用できる。省略時は空文字。
    /// </param>
    ///
    public ArchiveReader(Stream src, string password, bool leaveOpen = true, string sourceHint = null) :
        this(src, password, new(), leaveOpen, sourceHint) { }

    ///
    /// ArchiveReader
    ///
    /// <summary>
    /// Stream ベースで ArchiveReader クラスの新しいインスタンスを初期化する。
    /// </summary>
    ///
    /// <param name="src">アーカイブを読み取るシーク可能な Stream。</param>
    /// <param name="password">アーカイブのパスワード。</param>
    /// <param name="options">展開オプション。</param>
    /// <param name="leaveOpen">Stream の所有権を保持するかどうか。</param>
    /// <param name="sourceHint">
    /// <see cref="Source"/> プロパティに設定する任意のヒント文字列。
    /// 分割書庫では追加ボリュームを解決するため、先頭ボリュームのローカルパスが必須。
    /// URL 等は単一ボリュームの識別子としてのみ使用できる。省略時は空文字。
    /// </param>
    ///
    public ArchiveReader(Stream src, string password, ArchiveOption options, bool leaveOpen = true, string sourceHint = null) :
        this(null, src, sourceHint, new(password), options, dispose: !leaveOpen) { }

    ///
    /// ArchiveReader
    ///
    /// <summary>
    /// Stream ベースで ArchiveReader クラスの新しいインスタンスを初期化する。
    /// </summary>
    ///
    /// <param name="src">アーカイブを読み取るシーク可能な Stream。</param>
    /// <param name="password">パスワード問い合わせオブジェクト。</param>
    /// <param name="options">展開オプション。</param>
    /// <param name="leaveOpen">Stream の所有権を保持するかどうか。</param>
    /// <param name="sourceHint">
    /// <see cref="Source"/> プロパティに設定する任意のヒント文字列。
    /// 分割書庫では追加ボリュームを解決するため、先頭ボリュームのローカルパスが必須。
    /// URL 等は単一ボリュームの識別子としてのみ使用できる。省略時は空文字。
    /// </param>
    ///
    public ArchiveReader(Stream src, IQuery<string> password, ArchiveOption options, bool leaveOpen = true, string sourceHint = null) :
        this(null, src, sourceHint, new(password), options, dispose: !leaveOpen) { }

    ///
    /// ArchiveReader
    ///
    /// <summary>
    /// フォーマットを明示指定して Stream ベースで初期化する。
    /// シグネチャ判定が失敗する可能性のあるフォーマット（TAR など）向け。
    /// </summary>
    ///
    /// <param name="format">アーカイブフォーマット。</param>
    /// <param name="src">アーカイブを読み取るシーク可能な Stream。</param>
    /// <param name="password">パスワード問い合わせオブジェクト。</param>
    /// <param name="options">展開オプション。</param>
    /// <param name="leaveOpen">Stream の所有権を保持するかどうか。</param>
    /// <param name="sourceHint">
    /// <see cref="Source"/> プロパティに設定する任意のヒント文字列。
    /// 分割書庫では追加ボリュームを解決するため、先頭ボリュームのローカルパスが必須。
    /// URL 等は単一ボリュームの識別子としてのみ使用できる。省略時は空文字。
    /// </param>
    ///
    public ArchiveReader(Format format, Stream src, IQuery<string> password,
        ArchiveOption options, bool leaveOpen = true, string sourceHint = null) :
        this(format, src, sourceHint, new(password), options, dispose: !leaveOpen) { }

    ///
    /// ArchiveReader
    ///
    /// <summary>
    /// コアのコンストラクタ。全ての public コンストラクタはこの経路に集約される。
    /// </summary>
    ///
    /// <param name="hint">
    /// 書庫形式。null の場合は <paramref name="src"/> の先頭シグネチャから判定する。
    /// </param>
    /// <param name="src">書庫を読み取る Stream。</param>
    /// <param name="sourceHint"><see cref="Source"/> に設定する値。</param>
    /// <param name="password">パスワード問い合わせオブジェクト。</param>
    /// <param name="options">展開オプション。</param>
    /// <param name="dispose">
    /// true の場合は <paramref name="src"/> の所有権を受け取り、破棄・ctor 失敗時に閉じる。
    /// </param>
    ///
    /// <remarks>
    /// Stream 版コンストラクタの形式判定 (<see cref="FormatFactory.From(Stream)"/>) は
    /// null 検査の後、try 内で行う。コンストラクタ初期化子の引数で評価すると、
    /// src が null のときに ArgumentNullException ではなく NullReferenceException になり、
    /// シーク不可 Stream で判定が失敗したときに leaveOpen=false で所有権を受け取った
    /// Stream を誰も閉じなくなる。形式判定・Unknown 判定の失敗も、下の catch に集約した
    /// 失敗時の後始末（所有権を受け取った Stream を閉じ、finalizer を抑止）へ流す。
    /// パス版は拡張子フォールバックを持つ <see cref="FormatFactory.From(string)"/> の
    /// 結果を従来どおり渡す。
    /// </remarks>
    ///
    private ArchiveReader(Format? hint, Stream src, string sourceHint,
        PasswordQuery password, ArchiveOption options, bool dispose)
    {
        if (src is null)
        {
            GC.SuppressFinalize(this);
            throw new ArgumentNullException(nameof(src));
        }

        try
        {
            var format = hint ?? FormatFactory.From(src);
            if (format == Format.Unknown) throw new UnknownFormatException();

            Source  = sourceHint ?? string.Empty;
            Format  = format;
            Options = options;
            _password = password;

            var lib = Hook(SevenZipLibrary.Acquire());
            _lib  = lib;
            _core = lib.GetInArchive(format);

            if (format != Format.Zip && !options.IsDefaultCodePage())
                throw new ArgumentException(
                    $"ArchiveOption.Encoding/CodePage is only supported for Format.Zip, not {format}.",
                    nameof(options));

            if (format == Format.Zip && !options.IsDefaultCodePage())
                ApplyCodePage(lib, _core, options);

            var cb = Hook(new OpenCallback(Source) { Password = _password });
            var ss = new ArchiveStreamReader(src, dispose);
            ss.SetErrorHandler(cb.ErrorHandler);
            cb.Streams.Add(ss);

            _openStream   = ss;
            _openCallback = cb;

            var code = _core.Open(ss, IntPtr.Zero, cb);
            GC.KeepAlive(cb);
            GC.KeepAlive(ss);
            if (code != 0)
            {
                throw OpenFailure.Classify(code, cb.Exceptions.Count > 0 ? cb.Exceptions.Pop() : null);
            }

            Items = new ArchiveCollection(_core, _core.GetSupportedItemCount(), Source, format);
        }
        catch
        {
            var owned = _openStream is not null;
            try { Dispose(true); } catch { }
            if (dispose && !owned) { try { src.Dispose(); } catch { } }
            GC.SuppressFinalize(this);
            throw;
        }
    }

    #endregion

    #region Events

    ///
    /// FileExtracting
    ///
    /// <summary>
    /// 各ファイルの展開開始時に発火するイベント。
    /// </summary>
    /// <remarks>
    /// イベント引数の <see cref="ArchiveFileEventArgs.Cancel"/> を true にすると、
    /// そのファイル以降の処理がキャンセルされる。
    /// </remarks>
    ///
    public event EventHandler<ArchiveFileEventArgs> FileExtracting;

    ///
    /// FileExtracted
    ///
    /// <summary>
    /// 各ファイルの展開終了時に発火するイベント（成功・失敗問わず）。
    /// </summary>
    ///
    public event EventHandler<ArchiveFileEventArgs> FileExtracted;

    #endregion

    #region Properties

    ///
    /// Source
    ///
    /// <summary>
    /// Gets the archive path. Stream ベースで開いた場合は空文字を返す。
    /// </summary>
    ///
    public string Source { get; }

    ///
    /// Format
    ///
    /// <summary>
    /// Gets the archive format.
    /// </summary>
    ///
    public Format Format { get; }

    ///
    /// Items
    ///
    /// <summary>
    /// Gets the collection of archived items.
    /// </summary>
    ///
    public IReadOnlyList<ArchiveEntity> Items { get; }

    ///
    /// Options
    ///
    /// <summary>
    /// Gets the options to extract the provided archive.
    /// </summary>
    ///
    public ArchiveOption Options { get; }

    #endregion

    #region Methods

    ///
    /// Save
    ///
    /// <summary>
    /// Extracts all files and saves them in the specified directory.
    /// </summary>
    ///
    /// <param name="dest">
    /// Path of the directory to save. If the parameter is set to null
    /// or empty, the method invokes as a test mode.
    /// </param>
    ///
    public void Save(string dest) => Save(dest, null);

    ///
    /// Save
    ///
    /// <summary>
    /// Extracts all files except those matching the specified filter
    /// function and saves them in the specified directory.
    /// </summary>
    ///
    /// <param name="dest">
    /// Path of the directory to save. If the parameter is set to null
    /// or empty, the method invokes as a test mode.
    /// </param>
    ///
    /// <param name="progress">Progress object.</param>
    ///
    public void Save(string dest, IProgress<Report> progress) => Save(dest, null, progress);

    ///
    /// Save
    ///
    /// <summary>
    /// Extracts the files corresponding to the specified indices except
    /// those matching the specified filter function, and saves them
    /// in the specified directory.
    /// </summary>
    ///
    /// <param name="dest">
    /// Path of the directory to save. If the parameter is set to null
    /// or empty, the method invokes as a test mode.
    /// </param>
    /// <param name="src">
    /// Source indices to extract. 順序は問わない（内部で昇順へ正規化し重複を除去する）。
    /// null を指定した場合は全エントリを対象とする。
    /// </param>
    /// <param name="progress">Progress object.</param>
    ///
    public unsafe void Save(string dest, uint[] src, IProgress<Report> progress)
    {
        ThrowIfDisposed();

        var indices = Normalize(src);

        if (indices is { Length: > 0 } && indices[^1] >= (uint)Items.Count)
            throw new ArgumentOutOfRangeException(nameof(src), indices[^1],
                $"Index must be less than the number of items ({Items.Count}).");

        try
        {
            var test = dest.HasValue() ? 0 : 1;
            if (test != 0) indices = ExcludeFiltered(indices);
            var cb = CreateCallback(dest, indices, progress, null);
            var n    = (uint?)indices?.Length ?? uint.MaxValue;
            ExtractWithCleanup(cb, indices, n, test);
        }
        finally { _password.Reset(); }
    }

    ///
    /// Extract
    ///
    /// <summary>
    /// 指定したインデックスのエントリを指定 Stream に展開する。
    /// </summary>
    ///
    /// <param name="index">アーカイブ内のエントリインデックス。</param>
    /// <param name="output">展開結果の書き込み先 Stream（呼び出し側所有）。</param>
    /// <param name="progress">進捗を報告するオブジェクト。</param>
    ///
    public void Extract(int index, Stream output, IProgress<Report> progress = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        Extract(new Dictionary<int, Stream> { { index, output } }, progress);
    }

    ///
    /// Extract
    ///
    /// <summary>
    /// 指定したインデックスのエントリを対応する Stream に展開する（複数同時展開）。
    /// </summary>
    ///
    /// <param name="outputs">インデックス → 書き込み先 Stream のマップ。</param>
    /// <param name="progress">進捗を報告するオブジェクト。</param>
    ///
    public unsafe void Extract(IReadOnlyDictionary<int, Stream> outputs, IProgress<Report> progress = null)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(outputs);
        if (outputs.Count == 0) return;

        var indices = new uint[outputs.Count];
        var i = 0;
        foreach (var key in outputs.Keys)
        {
            if (key < 0 || key >= Items.Count)
                throw new ArgumentOutOfRangeException(nameof(outputs), key,
                    $"Index must be in the range [0, {Items.Count}).");
            indices[i++] = (uint)key;
        }
        Array.Sort(indices);

        try
        {
            var cb = CreateCallback(string.Empty, indices, progress, outputs);
            var n = (uint)indices.Length;
            ExtractWithCleanup(cb, indices, n, 0);
        }
        finally { _password.Reset(); }
    }

    ///
    /// Dispose
    ///
    /// <summary>
    /// Releases the unmanaged resources used by the ArchiveReader
    /// and optionally releases the managed resources.
    /// </summary>
    ///
    /// <param name="disposing">
    /// true to release both managed and unmanaged resources;
    /// false to release only unmanaged resources.
    /// </param>
    ///
    protected override void Dispose(bool disposing)
    {
        if (!disposing)
        {
            SevenZipLibrary.ReleaseFromFinalizerSafe(_lib);

            _lib          = null;
            _core         = null;
            _openStream   = null;
            _openCallback = null;
            return;
        }

        List<Exception> errors = null;
        void Cleanup(Action action)
        {
            try { action(); }
            catch (Exception e) { (errors ??= []).Add(e); }
        }

        Cleanup(() => _password?.Reset());

        Cleanup(() => (Items as IDisposable)?.Dispose());

        if (_core != null)
        {
            var core = _core;
            Cleanup(core.Close);
            Cleanup(() => _lib?.ReleaseComWrapper(core));
            _core = null;
        }
        _openStream   = null;
        _openCallback = null;
        Cleanup(_disposable.Dispose);

        if (errors is { Count: 1 }) ExceptionDispatchInfo.Capture(errors[0]).Throw();
        if (errors is { Count: > 1 }) throw new AggregateException("Multiple resources failed to dispose.", errors);
    }

    #endregion

    #region Implementations

    ///
    /// OpenPath
    ///
    /// <summary>
    /// パスを開いて Stream を返す（コンストラクタチェイン用のヘルパー）。
    /// </summary>
    ///
    private static Stream OpenPath(string src) => Io.Open(src);

    ///
    /// Hook
    ///
    /// <summary>
    /// Attaches the specified object as disposable.
    /// </summary>
    ///
    private T Hook<T>(T src) where T : IDisposable
    {
        _disposable.Add(src);
        return src;
    }

    ///
    /// ApplyCodePage
    ///
    /// <summary>
    /// Open() 前に ZIP のファイル名デコード用コードページを設定する。
    /// </summary>
    ///
    private static void ApplyCodePage(SevenZipLibrary.Lease lib, IInArchive core, ArchiveOption options)
    {
        ISetProperties setProps = null;
        try
        {
            setProps = lib.QueryInterface<ISetProperties>(core);
            if (setProps is not null)
            {
                var codePage = options.ResolveCodePage();
                var keys = new[] { "cp" };
                var vals = new[] { PropVariant.Create(codePage) };
                var pin = GCHandle.Alloc(vals, GCHandleType.Pinned);
                try
                {
                    var hr = setProps.SetProperties(keys, pin.AddrOfPinnedObject(), (uint)keys.Length);
                    if (hr != 0) throw new IOException(
                        $"コードページ {codePage} の設定に失敗しました (HRESULT: 0x{hr:X8})", hr);
                }
                finally { pin.Free(); }
            }
        }
        finally
        {
            lib.ReleaseComWrapper(setProps);
        }
    }

    ///
    /// ThrowIfDisposed
    ///
    /// <summary>
    /// 破棄済みの場合に <see cref="ObjectDisposedException"/> を投げる。
    /// </summary>
    ///
    /// <remarks>
    /// 破棄後は _core が null 化されるため、ガードが無いと原因の分からない
    /// NullReferenceException になる。ArchiveCollection と同じく明示的な例外で早期検出する。
    /// </remarks>
    ///
    private void ThrowIfDisposed()
    {
        if (Disposed) throw new ObjectDisposedException(nameof(ArchiveReader));
    }

    ///
    /// Normalize
    ///
    /// <summary>
    /// 展開対象インデックス配列を昇順・重複なしへ正規化した新しい配列を返す。
    /// </summary>
    ///
    /// <remarks>
    /// IInArchive::Extract は昇順ソート済みの配列を要求するため、非昇順や重複を含む配列は
    /// そのまま渡せない。呼び出し側の配列は破壊しない。
    /// </remarks>
    ///
    private static uint[] Normalize(uint[] src)
    {
        if (src is null || src.Length < 2) return src;

        var dest = (uint[])src.Clone();
        Array.Sort(dest);

        var n = 1;
        for (var i = 1; i < dest.Length; ++i)
        {
            if (dest[i] == dest[n - 1]) continue;
            dest[n++] = dest[i];
        }
        return n == dest.Length ? dest : dest[..n];
    }

    /// <summary>
    /// <see cref="ArchiveOption.Filter"/> に一致するエントリを検査対象から除いたインデックス配列を返す。
    /// </summary>
    /// <param name="src">昇順・重複なしのインデックス配列。null は全エントリを表す。</param>
    /// <returns>除いた後の配列。Filter が未指定なら <paramref name="src"/> をそのまま返す。</returns>
    private uint[] ExcludeFiltered(uint[] src)
    {
        if (Options.Filter is not { } filter) return src;

        var dest = new List<uint>();
        for (var i = 0; i < (src?.Length ?? Items.Count); ++i)
        {
            var index = src?[i] ?? (uint)i;
            var item  = Items[(int)index];
            try
            {
                if (!item.FullName.HasValue() || !filter(item)) dest.Add(index);
            }
            catch (Exception e) when (!CallbackBase.IsFatalException(e))
            {
                throw new SevenZipException(SevenZipCode.UnknownError, e);
            }
        }
        return [.. dest];
    }

    ///
    /// CreateCallback
    ///
    /// <summary>
    /// Creates a new instance of the ExtractCallback class with the
    /// specified arguments.
    /// </summary>
    ///
    private ExtractCallback CreateCallback(string dest, uint[] src, IProgress<Report> progress,
        IReadOnlyDictionary<int, Stream> streamOutputs)
    {
        return new(Source, Items, src?.Length ?? Items.Count, progress)
        {
            Destination    = dest ?? string.Empty,
            Password       = _password,
            Filter         = Options.Filter,
            StreamOutputs  = streamOutputs,
            OnFileStarted  = RaiseFileExtracting,
            OnFileFinished = RaiseFileExtracted,
        };
    }

    /// <summary>
    /// 展開と後始末の両方の失敗を保持し、出力ストリームを必ず解放する。
    /// </summary>
    private unsafe void ExtractWithCleanup(ExtractCallback callback, uint[] indices, uint count, int test)
    {
        Exception operationError = null;
        try
        {
            AttachInputStreams(callback.ErrorHandler);
            try
            {
                int code;
                callback.IsTest = test != 0;
                fixed (uint* p = indices) { code = _core.Extract(p, count, test, callback); }
                GC.KeepAlive(callback);
                callback.ThrowIfError(code, checkPassword: true);
                callback.ThrowIfError(callback.RestoreDirectoryAttributes());
            }
            finally { AttachInputStreams(_openCallback?.ErrorHandler); }
        }
        catch (Exception error) { operationError = error; }

        Exception cleanupError = null;
        try { callback.Dispose(); }
        catch (Exception error) { cleanupError = error; }

        callback.FinishPending();

        if (operationError is not null && cleanupError is not null)
            throw new AggregateException("Extraction and its cleanup both failed.", operationError, cleanupError);
        if (operationError is not null) ExceptionDispatchInfo.Capture(operationError).Throw();
        if (cleanupError is not null) ExceptionDispatchInfo.Capture(cleanupError).Throw();
    }

    ///
    /// AttachInputStreams
    ///
    /// <summary>
    /// 入力書庫とボリュームの全 Stream について、I/O 例外の通知先を設定し、
    /// 前回操作で記録した例外をリセットする。
    /// </summary>
    ///
    /// <remarks>
    /// ArchiveStreamBase は最初の例外だけを通知する (CompareExchange) ため、リセットしないと
    /// 2 回目以降の操作で同じ reader の読み取り失敗が通知されない。
    /// OpenCallback.Streams は先頭 Stream と open 時に開いた全ボリュームを保持している。
    /// </remarks>
    ///
    private void AttachInputStreams(Action<Exception> handler)
    {
        if (_openCallback is null) return;
        foreach (var stream in _openCallback.Streams) stream.ResetErrorHandler(handler);
    }

    ///
    /// RaiseFileExtracting / RaiseFileExtracted
    ///
    /// <summary>
    /// 外部 Action 経由で各イベントを発火するヘルパー。
    /// </summary>
    ///
    private void RaiseFileExtracting(ArchiveFileEventArgs args) =>
        FileExtracting?.Invoke(this, args);

    private void RaiseFileExtracted(ArchiveFileEventArgs args) =>
        FileExtracted?.Invoke(this, args);

    #endregion

    #region Fields
    private IInArchive _core;
    private SevenZipLibrary.Lease _lib;
    private readonly PasswordQuery _password;
    private readonly DisposableContainer _disposable = new();
    private object _openStream;
    private OpenCallback _openCallback;
    #endregion
}
