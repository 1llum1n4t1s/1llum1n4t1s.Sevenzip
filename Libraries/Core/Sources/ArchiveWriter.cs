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
using System.Runtime.InteropServices;
namespace Cube.FileSystem.SevenZip;

/// <summary>
/// 新しいアーカイブを作成する機能を提供する。
/// </summary>
/// <remarks>
/// <para>
/// スレッドセーフではない。1 インスタンスを生成から破棄まで<b>同時に触るスレッドは常に 1 つ</b>に
/// 保つ必要がある。スレッドを跨いで受け渡すこと自体は、直列化プリミティブ
/// (<c>SemaphoreSlim</c> / <c>lock</c> / <c>await</c>) による happens-before があれば可
/// (スレッドアフィニティは要求しない)。単純な非同期利用は一連の処理を Task.Run で包む。
/// </para>
/// <para>
/// <b>スケーラビリティ注意</b>: 保存中は新規・置換対象の入力ファイルを操作完了まで
/// 開いたまま保持する。そのため同時に開く <see cref="System.IO.FileStream"/> ハンドル数と
/// バッファメモリは対象ファイル数に比例し、<c>ThreadCount</c> では減らない。
/// 大量のファイルは書庫を分けて保存すること。
/// </para>
/// <para>
/// <b>並列実行注意</b>: 同一プロセス内で複数の <see cref="ArchiveWriter"/> を
/// 同時に動作させることは現状サポートしていない。コールバックの同期は 1 つの圧縮操作の
/// 内側だけを対象としており、複数インスタンスを跨いだ並行利用は検証していないため。
/// サーバーサイドでは 1 度に 1 つの圧縮のみ実行するよう直列化すること。
/// </para>
/// <para>
/// <b>パスワード変更 + rename 併用の注意</b>:
/// <see cref="Update(System.IO.Stream, System.IO.Stream, System.Collections.Generic.IReadOnlyDictionary{int, string}, string, System.IProgress{Report}, bool, bool, bool)"/>
/// で rename エントリを指定した場合、既存エントリのデータがそのまま再利用される (再圧縮なし)。
/// このとき <c>Options.Password</c> を変更しても、rename エントリ/保持エントリは
/// <b>元のパスワードで暗号化されたまま</b>保持される。新規追加エントリは新しいパスワードで
/// 暗号化されるため、結果としてハイブリッド暗号化アーカイブが生成される点に注意。
/// 意図しないハイブリッド化を避けたい場合は、全エントリを <see cref="Add(string, string)"/>
/// で明示的に再追加する (newdata=1 フラグで再圧縮されパスワードも統一される)。
/// </para>
/// </remarks>
public sealed class ArchiveWriter : DisposableBase
{
    #region Constructors

    /// <summary>
    /// 指定したフォーマットで ArchiveWriter クラスの新しいインスタンスを初期化する。
    /// </summary>
    /// <param name="format">アーカイブフォーマット。</param>
    public ArchiveWriter(Format format) : this(format, new()) { }

    /// <summary>
    /// 指定したフォーマットとオプションで ArchiveWriter クラスの新しいインスタンスを初期化する。
    /// </summary>
    /// <param name="format">アーカイブフォーマット。</param>
    /// <param name="options">アーカイブ作成オプション。</param>
    /// <exception cref="UnknownFormatException">
    /// format が <see cref="Format.Unknown"/> の場合。
    /// </exception>
    public ArchiveWriter(Format format, CompressionOption options)
    {
        if (format == Format.Unknown)
        {
            GC.SuppressFinalize(this);
            throw new UnknownFormatException();
        }

        Format  = format;
        Options = options;
        try
        {
            _lib = SevenZipLibrary.Acquire();

            IOutArchive archive = null;
            try { archive = _lib.GetOutArchive(format); }
            finally { _lib.ReleaseComWrapper(archive); }
        }
        catch
        {
            try { Dispose(true); } catch { }
            GC.SuppressFinalize(this);
            throw;
        }
    }

    #endregion

    #region Events

    /// <summary>
    /// 各ファイルの圧縮開始時に発火するイベント。
    /// </summary>
    /// <remarks>
    /// イベント引数の <see cref="ArchiveFileEventArgs.Cancel"/> を true にすると、
    /// そのファイル以降の処理がキャンセルされる。
    /// </remarks>
    public event EventHandler<ArchiveFileEventArgs> FileCompressing;

    /// <summary>
    /// 各ファイルの圧縮終了時に発火するイベント（成功・失敗問わず）。
    /// </summary>
    public event EventHandler<ArchiveFileEventArgs> FileCompressed;

    /// <summary>
    /// <see cref="CompressionOption.SkipInaccessibleFiles"/> が true のとき、
    /// 読み取り不能または安全に追跡できないアイテムをスキップした際に発火するイベント。
    /// </summary>
    /// <remarks>
    /// イベント引数 (<see cref="FileSkippedEventArgs"/>) には対象アイテムのパス・相対パス・
    /// 原因例外が入る。呼び出し側はログ出力や UI 通知に利用できる。
    /// </remarks>
    public event EventHandler<FileSkippedEventArgs> FileSkipped;

    #endregion

    #region Properties

    /// <summary>
    /// アーカイブフォーマットを取得する。
    /// </summary>
    public Format Format { get; }

    /// <summary>
    /// アーカイブ作成時のオプションを取得する。
    /// </summary>
    public CompressionOption Options { get; }

    /// <summary>
    /// 直近の <see cref="Save(string)"/> / <see cref="Update(string, string)"/> で生成された
    /// バックアップファイル (.bak) のパスを取得する。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="CompressionOption.KeepBackupOnUpdate"/> が <c>true</c> の場合のみ値が設定される。
    /// <c>false</c> または .bak が生成されなかった場合 (新規 Save 等) は null。
    /// </para>
    /// <para>
    /// 呼び出し側はこのパスのファイルを任意のタイミングで削除する責任を持つ。
    /// 複数回 Save / Update を呼ぶと値は最後の操作のもので上書きされるが、
    /// <b>前回値は上書き前に自動削除される</b>ため「古い .bak が孤立する」問題は発生しない。
    /// 全履歴が必要な場合は <see cref="BackupPaths"/> を参照。
    /// </para>
    /// </remarks>
    public string LastBackupPath { get; private set; }

    /// <summary>
    /// このインスタンスで発生した全てのバックアップ (.bak) パスを取得する。
    /// </summary>
    /// <remarks>
    /// <see cref="CompressionOption.KeepBackupOnUpdate"/> が <c>true</c> の場合に、
    /// Save / Update の呼び出しごとに追記される。古い .bak は <see cref="LastBackupPath"/>
    /// 更新時に自動削除されるため通常は 1 要素だが、自動削除が失敗したケースでは
    /// 履歴が残るのでクリーンアップ漏れの検出に使える。
    /// </remarks>
    public System.Collections.Generic.IReadOnlyList<string> BackupPaths => _backupPaths;

    /// <summary>
    /// 直近の <see cref="Update(string, string)"/> 等で生成された作業用 tmp ファイルのパス。
    /// 削除に失敗したのが作業用フォルダー (TAR の中間出力、ロック中ファイルの一時コピー) の場合は、
    /// そのフォルダーのパス。
    /// </summary>
    /// <remarks>
    /// 正常完了時は null。異常終了 (SMB 切断、ネットワーク障害等) でクリーンアップが失敗した
    /// 場合のみ値が残る。呼び出し側は catch ブロックでこの値を確認して手動削除すること。
    /// </remarks>
    public string LastTempPath { get; private set; }

    #endregion

    #region Methods

    /// <summary>
    /// 指定したファイルまたはディレクトリをアーカイブに追加する。
    /// </summary>
    /// <param name="src">ファイルまたはディレクトリのパス。</param>
    /// <remarks>
    /// アーカイブ内の相対パスにはファイル名（Io.GetFileName）を使用する。
    /// </remarks>
    public void Add(string src) => Add(src, Io.GetFileName(src));

    /// <summary>
    /// 指定したファイルまたはディレクトリをアーカイブに追加する。
    /// </summary>
    /// <param name="src">ファイルまたはディレクトリのパス。</param>
    /// <param name="name">アーカイブ内の相対パス。</param>
    public void Add(string src, string name)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(name);
        var safe = SanitizeRelativeName(name);
        if (!safe.HasValue())
            throw new ArgumentException(
                $"name '{name}' resolved to empty after sanitization.", nameof(name));

        var e = new RawEntity(src, safe);
        if (!e.Exists) throw new FileNotFoundException(e.FullName);

        var mark = _items.Count;
        try { AddRecursive(e); }
        catch
        {
            _items.RemoveRange(mark, _items.Count - mark);
            throw;
        }
    }

    /// <summary>
    /// 指定した Stream をアーカイブエントリとして追加する（一時ファイル経由）。
    /// </summary>
    /// <param name="src">読み取り可能な Stream。呼び出し時点で中身を読み切って一時ファイルに退避する。</param>
    /// <param name="name">アーカイブ内の相対パス（ファイル名）。</param>
    /// <remarks>
    /// 現在の実装は Stream を一時ファイル (%TEMP%) にコピーし、通常の path ベース追加として扱う。
    /// Save/Update 完了後の Dispose 時に一時ファイルは削除される。
    /// src は呼び出し後に呼び出し側が自由に Dispose してよい。
    /// </remarks>
    public void Add(Stream src, string name)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(src);
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("name is required", nameof(name));

        var safe = SanitizeRelativeName(name);
        if (!safe.HasValue())
            throw new ArgumentException(
                $"name '{name}' resolved to empty after sanitization.", nameof(name));

        if (_streamTempDir is null)
        {
            _streamTempDir = Path.Combine(Path.GetTempPath(), $"SevenZipStream_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_streamTempDir);
        }

        var tempFile = Path.Combine(_streamTempDir, InputFile.ToTempName(Io.GetFileName(safe)));
        using (var dst = new FileStream(tempFile, FileMode.Create, FileAccess.Write,
            FileShare.None, bufferSize: FileSystemHelper.DefaultBufferSize))
        {
            src.CopyTo(dst, bufferSize: FileSystemHelper.DefaultBufferSize);
        }

        var e = new RawEntity(tempFile, safe);
        if (e.Exists) _items.Add(e);
    }

    /// <summary>
    /// 追加済みの全ファイルおよびディレクトリをクリアする。
    /// </summary>
    /// <remarks>
    /// Remove で登録した削除対象パスもあわせてクリアする。
    /// </remarks>
    public void Clear()
    {
        ThrowIfDisposed();
        _items.Clear();
        _removeNames.Clear();
    }

    /// <summary>
    /// 新しいアーカイブを作成して指定したパスに保存する。
    /// </summary>
    /// <param name="dest">アーカイブの保存先パス。</param>
    public void Save(string dest) => Save(dest, null);

    /// <summary>
    /// 新しいアーカイブを作成して指定したパスに保存する。
    /// </summary>
    /// <param name="dest">アーカイブの保存先パス。</param>
    /// <param name="progress">進捗を報告するオブジェクト。null の場合は報告しない。</param>
    /// <exception cref="ArchiveUpdateException">
    /// <see cref="CompressionOption.AtomicSave"/> = true 時、tmp → dest の rename 失敗後の
    /// ロールバック (.bak からの復元) も失敗した場合。<see cref="ArchiveUpdateException.BackupPath"/>
    /// に .bak パスが入っているので呼び出し側が手動復旧できる。
    /// </exception>
    /// <exception cref="System.IO.IOException">
    /// 空き容量不足 / ディスクエラー / ファイル競合など通常の I/O 失敗。
    /// </exception>
    public void Save(string dest, IProgress<Report> progress)
    {
        BeginOperation();
        Options.Validate(Format);

        if (Options.AtomicSave) ThrowIfDirectory(dest);

        var dir = Io.GetDirectoryName(dest);
        Io.CreateDirectory(dir);

        if (Options.AtomicSave)
        {
            SaveAtomic(dest, progress);
            return;
        }

        if (Format == Format.Tar)
        {
            if (Options.VolumeSize > 0)
                throw new NotSupportedException(
                    "VolumeSize is not supported when saving Format.Tar archives.");
            SaveAsTar(dest, FilterItems(_items), progress);
            if (Options.FlushToDisk) FileSystemHelper.FlushFile(dest);
            return;
        }

        if (Options.VolumeSize > 0)
        {
            var tempPath = Path.Combine(Path.GetTempPath(),
                $"SevenZipVol_{Guid.NewGuid():N}.tmp");
            Cleanup.Run(() =>
            {
                using (var ss = new ArchiveStreamWriter(Io.Create(tempPath)))
                {
                    SaveAs(ss, FilterItems(_items), Format, progress);
                }
                SplitFileIntoVolumes(tempPath, dest, Options.VolumeSize, Options.FlushToDisk);
            }, () => DeleteTempFile(tempPath));
            return;
        }

        using (var single = new ArchiveStreamWriter(Io.Create(dest)))
        {
            SaveAs(single, FilterItems(_items), Format, progress);
        }
        if (Options.FlushToDisk) FileSystemHelper.FlushFile(dest);
    }

    /// <summary>
    /// AtomicSave モード: tmp file → atomic rename で dest を書き出す。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 書き込み途中のクラッシュで元 dest が破損しないことを保証する。
    /// dest と同一ディレクトリに <c>{GUID}.ext</c> tmp を作成 → 書き込み完了 →
    /// 既存 dest があれば <c>{GUID}.bak</c> に退避 → tmp を dest へリネームの順。
    /// </para>
    /// <para>
    /// FlushToDisk=true の場合、tmp 書き込み直後に <c>FlushFileBuffers</c> を呼んでから rename する。
    /// </para>
    /// </remarks>
    private void SaveAtomic(string dest, IProgress<Report> progress)
    {
        var destDir  = Io.GetDirectoryName(dest) ?? ".";
        var destExt  = Path.GetExtension(dest);
        var tempPath = Path.Combine(destDir, $"{Guid.NewGuid():N}{destExt}.tmp");
        var backup   = Io.Exists(dest)
            ? Path.Combine(destDir, $"{Guid.NewGuid():N}.bak")
            : null;

        FileSystemHelper.EnsureEnoughFreeSpace(destDir, dest);

        ReplaceViaTemp(tempPath, dest, backup, () =>
        {
            if (Format == Format.Tar)
            {
                SaveAsTar(tempPath, FilterItems(_items), progress, nameSource: dest);
            }
            else
            {
                using var single = new ArchiveStreamWriter(Io.Create(tempPath));
                SaveAs(single, FilterItems(_items), Format, progress);
            }

            if (Options.FlushToDisk) FileSystemHelper.FlushFile(tempPath);
        }, (_, restoreEx) => restoreEx);
    }

    /// <summary>
    /// 一時ファイルへ書き出した後、dest の退避・置換・復元と後始末を行う。
    /// </summary>
    /// <param name="tempPath">新しいアーカイブを書き出す一時ファイル。</param>
    /// <param name="dest">最終的な保存先。</param>
    /// <param name="backup">dest の退避先。退避が不要な場合は null。</param>
    /// <param name="write">tempPath へ書き出す処理。</param>
    /// <param name="restoreFailure">
    /// 移動の例外と復元の例外から、<see cref="ArchiveUpdateException"/> の内部例外を作る処理。
    /// </param>
    /// <remarks>
    /// dest がフォルダーの場合は、退避すると後始末で中身ごと削除されるため、
    /// 書き出す前と退避する前の両方で拒否する。
    /// </remarks>
    private void ReplaceViaTemp(string tempPath, string dest, string backup, Action write,
        Func<Exception, Exception, Exception> restoreFailure)
    {
        ThrowIfDirectory(dest);

        try
        {
            write();
            ThrowIfDirectory(dest);

            if (backup is not null) MoveFile(dest, backup);

            try { MoveFile(tempPath, dest); }
            catch (Exception ex)
            {
                if (backup is not null)
                {
                    try { MoveFile(backup, dest); }
                    catch (Exception restoreEx)
                    {
                        throw new ArchiveUpdateException(
                            $"Failed to restore original archive. Backup is at: {backup}",
                            originalPath: dest,
                            backupPath:   backup,
                            restoreFailure(ex, restoreEx));
                    }
                }
                throw;
            }

            CompleteBackup(backup);
        }
        catch (ArchiveUpdateException)
        {
            if (Io.Exists(tempPath)) LastTempPath = tempPath;
            throw;
        }
        catch
        {
            try
            {
                if (Io.Exists(tempPath)) Io.Delete(tempPath);
            }
            catch
            {
                LastTempPath = tempPath;
            }
            throw;
        }
    }

    /// <summary>
    /// 保存先がフォルダー、または末尾が区切り文字の場合に <see cref="IOException"/> を投げる。
    /// </summary>
    private static void ThrowIfDirectory(string dest)
    {
        if (Path.EndsInDirectorySeparator(dest) || Io.IsDirectory(dest))
            throw new IOException($"The destination is a directory: '{dest}'.");
    }

    /// <summary>
    /// 新しいアーカイブを作成して指定した Stream に書き込む。
    /// </summary>
    /// <param name="dest">書き込み先 Stream（呼び出し側所有）。シーク可能であることが必要。</param>
    /// <param name="progress">進捗を報告するオブジェクト。</param>
    /// <param name="leaveOpen">true の場合、完了後に <paramref name="dest"/> を Dispose しない。既定値は true。</param>
    /// <remarks>
    /// <para>
    /// TAR フォーマットは一時ファイル経由で構築される（中間ストリームはランダムアクセスを要求するため）。
    /// </para>
    /// <para>
    /// 7z / ZIP / GZip / BZip2 / XZ は <paramref name="dest"/> の現在位置から書き込む。TAR と WIM は
    /// 現在位置にかかわらず先頭から書き込み、先頭より後ろにある既存のデータも置き換える。
    /// </para>
    /// <para>
    /// オプションはパス版 <see cref="Save(string, IProgress{Report})"/> と同じ
    /// <c>CompressionOption.Validate</c> で検証する (Tar + Password、負の ThreadCount 等を拒否)。
    /// <paramref name="leaveOpen"/> が false の場合、処理を開始した後は成功・失敗を問わず
    /// <paramref name="dest"/> を Dispose する (FlushToDisk の同期は Dispose より前に行う)。
    /// 引数・オプション検証で失敗した場合は処理を開始していないため Dispose しない。
    /// </para>
    /// </remarks>
    /// <exception cref="NotSupportedException">
    /// <see cref="CompressionOption.VolumeSize"/> &gt; 0 または <see cref="CompressionOption.AtomicSave"/> = true の場合。
    /// </exception>
    public void Save(Stream dest, IProgress<Report> progress = null, bool leaveOpen = true)
    {
        BeginOperation();
        ArgumentNullException.ThrowIfNull(dest);
        Options.Validate(Format);

        if (Options.VolumeSize > 0)
            throw new NotSupportedException("VolumeSize is not supported for Stream output.");
        if (Options.AtomicSave)
            throw new NotSupportedException("AtomicSave is not supported for Stream output.");

        Cleanup.Run(() =>
        {
            if (Format == Format.Tar)
            {
                var tempPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.tmp");
                Cleanup.Run(() =>
                {
                    SaveAsTar(tempPath, FilterItems(_items), progress);
                    using var fs = Io.Open(tempPath);
                    dest.Position = 0;
                    fs.CopyTo(dest, bufferSize: FileSystemHelper.DefaultBufferSize);
                    dest.SetLength(dest.Position);
                }, () => DeleteTempFile(tempPath));
            }
            else
            {
                using var ss = new ArchiveStreamWriter(dest, dispose: false);
                SaveAs(ss, FilterItems(_items), Format, progress);
                ss.Truncate();
            }

            if (Options.FlushToDisk) FileSystemHelper.FlushToDiskIfFileStream(dest);
        }, () =>
        {
            if (!leaveOpen) dest.Dispose();
        });
    }

    /// <summary>
    /// 既存アーカイブから削除するアイテムの相対パスを登録する。
    /// </summary>
    /// <param name="relativeName">削除対象の相対パス。</param>
    /// <remarks>
    /// Update 呼び出し時に適用される。
    /// ディレクトリを指定した場合はその配下のファイルも全て削除される。
    /// </remarks>
    public void Remove(string relativeName)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(relativeName);
        var normalized = relativeName.Replace('/', '\\').TrimEnd('\\');
        if (string.IsNullOrWhiteSpace(normalized))
            throw new ArgumentException(
                "relativeName resolved to empty after normalization.", nameof(relativeName));
        _removeNames.Add(normalized);
    }

    /// <summary>
    /// 既存アーカイブを更新する。
    /// </summary>
    /// <param name="source">既存アーカイブのパス。</param>
    /// <param name="dest">保存先のパス。</param>
    /// <remarks>
    /// Add で追加したアイテムの追加・同名パスの置換、Remove で指定したアイテムの削除を行う。
    /// 同じパス（大文字小文字は区別しない）を複数回 Add した場合は、最後に追加したものだけを使う。
    /// ソースアーカイブのパスワードは Options.Password を使用する。
    /// </remarks>
    public void Update(string source, string dest) => Update(source, dest, null, null);

    /// <summary>
    /// 既存アーカイブを更新する（進捗報告付き）。
    /// </summary>
    /// <param name="source">既存アーカイブのパス。</param>
    /// <param name="dest">保存先のパス。</param>
    /// <param name="progress">進捗を報告するオブジェクト。</param>
    /// <remarks>
    /// ソースアーカイブのパスワードは Options.Password を使用する。
    /// </remarks>
    public void Update(string source, string dest, IProgress<Report> progress) =>
        Update(source, dest, null, progress);

    /// <summary>
    /// 既存アーカイブを更新する（ソースパスワード指定・進捗報告付き）。
    /// </summary>
    /// <param name="source">既存アーカイブのパス。</param>
    /// <param name="dest">保存先のパス。</param>
    /// <param name="sourcePassword">
    /// ソースアーカイブの読み取りパスワード。
    /// null の場合は <see cref="CompressionOption.Password"/> を**ソース解凍にも流用**する。
    /// 入力と出力で異なるパスワードを使いたい場合は、必ず明示的に sourcePassword を渡すこと。
    /// 入力が平文アーカイブの場合は sourcePassword は無視される (7z.dll はパスワード要求しない)。
    /// </param>
    /// <param name="progress">進捗を報告するオブジェクト。</param>
    /// <remarks>
    /// TAR フォーマットはインプレース更新をサポートしないため例外をスローする。
    /// source と dest が同じパスを指す場合、または <see cref="CompressionOption.AtomicSave"/> = true の場合は
    /// 一時ファイルを経由して安全に更新する。
    /// 暗号化されたソリッド 7z の削除・置換では、出力パスワードが未指定なら組み直したデータを
    /// sourcePassword で暗号化する。sourcePassword と異なる出力パスワードを指定した場合は、
    /// 7z.dll の制約により失敗する (元のアーカイブは変更しない)。
    /// </remarks>
    /// <exception cref="ArchiveUpdateException">
    /// 自己更新 (source == dest) または AtomicSave モードで、rename 失敗後のロールバックも失敗した場合。
    /// <see cref="ArchiveUpdateException.BackupPath"/> / <see cref="ArchiveUpdateException.OriginalPath"/>
    /// から手動復旧可能。
    /// </exception>
    /// <exception cref="System.NotSupportedException">TAR フォーマットへの Update 呼び出し。</exception>
    /// <exception cref="System.IO.IOException">空き容量不足 / ディスクエラー / ファイル競合等。</exception>
    public void Update(string source, string dest, string sourcePassword, IProgress<Report> progress)
    {
        BeginOperation();
        if (Format == Format.Tar)
            throw new NotSupportedException("Update is not supported for TAR format.");

        Options.Validate(Format);

        if (Options.VolumeSize > 0)
            throw new NotSupportedException("VolumeSize is not supported by Update.");

        var srcFull  = Path.GetFullPath(source);
        var destFull = Path.GetFullPath(dest);
        var sameFile = string.Equals(srcFull, destFull, StringComparison.OrdinalIgnoreCase);

        var useTempThenRename = sameFile || Options.AtomicSave;

        var destDir = Path.GetDirectoryName(destFull);
        var actualDest = useTempThenRename
            ? Path.Combine(destDir, $"{Guid.NewGuid():N}{Path.GetExtension(destFull)}")
            : dest;

        var needsBackup = sameFile || (Options.AtomicSave && Io.Exists(dest));
        var backup = needsBackup
            ? Path.Combine(destDir, $"{Guid.NewGuid():N}.bak")
            : null;

        if (useTempThenRename) FileSystemHelper.EnsureEnoughFreeSpace(destDir, dest);

        void Write()
        {
            var dir = Io.GetDirectoryName(actualDest);
            Io.CreateDirectory(dir);
            if (useTempThenRename) ThrowIfDirectory(dest);

            ArchiveStreamReader inStream = null;
            ArchiveStreamWriter outStream = null;
            Cleanup.Run(() =>
            {
                inStream  = new ArchiveStreamReader(Io.Open(source));
                outStream = new ArchiveStreamWriter(Io.Create(actualDest));
                UpdateCore(inStream, outStream, source, sourcePassword ?? Options.Password, progress);
            }, () =>
            {
                Cleanup.DisposeBoth(outStream, inStream);
            });

            if (Options.FlushToDisk) FileSystemHelper.FlushFile(actualDest);
        }

        if (useTempThenRename)
            ReplaceViaTemp(actualDest, dest, backup, Write, (ex, restoreEx) => new AggregateException(ex, restoreEx));
        else Write();
    }

    /// <summary>
    /// 既存アーカイブを Stream ベースで更新する。
    /// </summary>
    /// <param name="source">既存アーカイブを読み取る Stream（シーク可能）。</param>
    /// <param name="dest">更新後アーカイブを書き込む Stream（シーク可能）。</param>
    /// <param name="sourcePassword">ソースアーカイブのパスワード。null の場合は Options.Password を使用する。</param>
    /// <param name="progress">進捗を報告するオブジェクト。</param>
    /// <param name="leaveSourceOpen">true の場合、完了後に source を Dispose しない。既定値は true。</param>
    /// <param name="leaveDestOpen">true の場合、完了後に dest を Dispose しない。既定値は true。</param>
    /// <remarks>
    /// source と dest に同じ Stream インスタンスを渡した場合、一度 MemoryStream にコピーしてから
    /// 更新処理を行い、結果を元の Stream に書き戻す（大型アーカイブではメモリ消費に注意）。
    /// </remarks>
    public void Update(Stream source, Stream dest, string sourcePassword = null,
        IProgress<Report> progress = null, bool leaveSourceOpen = true, bool leaveDestOpen = true) =>
        Update(source, dest, renameMap: null, sourcePassword, progress, leaveSourceOpen, leaveDestOpen);


    /// <summary>
    /// 既存アーカイブを Stream ベースで更新し、保持エントリに対して rename を適用する。
    /// </summary>
    /// <param name="source">既存アーカイブを読み取る Stream（シーク可能）。</param>
    /// <param name="dest">更新後アーカイブを書き込む Stream（シーク可能）。</param>
    /// <param name="renameMap">
    /// 既存エントリのインデックス (<see cref="ArchiveEntity.Index"/>) をキーとした、新しい相対パスのマップ。
    /// 値が null または空文字列のエントリは削除扱いとなる（<see cref="Remove(string)"/> と同じ効果）。
    /// </param>
    /// <param name="sourcePassword">ソースアーカイブのパスワード。null の場合は Options.Password を使用する。</param>
    /// <param name="progress">進捗を報告するオブジェクト。</param>
    /// <param name="leaveSourceOpen">true の場合、完了後に source を Dispose しない。既定値は true。</param>
    /// <param name="leaveDestOpen">true の場合、完了後に dest を Dispose しない。既定値は true。</param>
    /// <param name="allowDestructiveOnWritebackFailure">
    /// 自己参照 (source == dest) 時の書き戻しフェーズで例外が発生した場合に、dest を長さ 0 に truncate して
    /// サイレント破損を防ぐ挙動を許可するかどうか。既定値 <c>false</c> の場合は truncate せずに例外を伝播し、
    /// dest の状態は呼び出し側に委ねられる (部分書き込み状態の可能性あり)。
    /// </param>
    /// <remarks>
    /// <para>
    /// rename 処理は既存エントリのデータをそのまま再利用し、パスのみ差し替える（新規圧縮は発生しない）。
    /// 同時に <see cref="Add(string, string)"/> / <see cref="Add(Stream, string)"/> / <see cref="Remove(string)"/>
    /// による操作も適用できる。renameMap と Add に同じパスが現れた場合は Add の内容が優先される
    /// （Add のデータで置換される）。このとき rename 元のエントリは Add のデータで置き換えられ、
    /// 同じパスのエントリが 2 つ出力されることはない。Add との照合は rename 後のパスで行うため、
    /// rename 元の旧パスと同じパスを Add した場合は、rename 後のエントリとは別の新規エントリになる。
    /// </para>
    /// <para>
    /// rename 後のパスが、保持される他のエントリ (rename 後のパスを含む) と大文字小文字を
    /// 区別せず一致する場合は、同名エントリの重複を作らないよう <see cref="ArgumentException"/> で
    /// 拒否する (書き込み開始前に検出する)。互いの名前の入れ替え (a → b, b → a) は衝突しない。
    /// </para>
    /// <para>
    /// rename したエントリはパス以外の属性 (ディレクトリかどうか、属性、作成・更新・アクセス日時等) を
    /// 元のエントリから引き継ぐ。
    /// </para>
    /// <para>
    /// オプションはパス版と同じ <c>CompressionOption.Validate</c> で検証する。
    /// <see cref="CompressionOption.VolumeSize"/> &gt; 0 と <see cref="CompressionOption.AtomicSave"/> = true は
    /// Stream 出力では実現できないため <see cref="NotSupportedException"/> で拒否する。
    /// <paramref name="leaveSourceOpen"/> / <paramref name="leaveDestOpen"/> が false の Stream は、
    /// 処理を開始した後は成功・失敗を問わず Dispose する (FlushToDisk の同期は Dispose より前)。
    /// source と dest が同一インスタンスの場合は、どちらかが false なら 1 回だけ Dispose する。
    /// 引数・オプション検証で失敗した場合は Dispose しない。
    /// ただし renameMap の内容（index 範囲・rename 先の衝突）は書庫を開いた後に検証するため、
    /// その失敗は「処理開始後」として扱い Dispose する。
    /// </para>
    /// <para>
    /// <b>自己参照 (source == dest) の挙動:</b> 一度 MemoryStream に読み出してから書き戻すため、
    /// アーカイブサイズが大きいと最悪 <b>元サイズ + 新サイズ + MemoryStream の内部バッファ成長 (各最大 2x)</b>
    /// でピーク <b>2〜4 倍</b> のメモリを消費する。10MB 以上のアーカイブでは path ベース
    /// <see cref="Update(string, string, string, IProgress{Report})"/> の利用を推奨する。
    /// </para>
    /// <para>
    /// <b>OOM 時の dest 保護:</b> 自己参照更新中に <see cref="OutOfMemoryException"/> や
    /// UpdateCore 内部例外が発生した場合、元の dest 内容を維持するために処理は
    /// <b>MemoryStream ローカルバッファの生成完了までは dest に書き込まない</b>。
    /// 書き戻しフェーズ中に例外が起きた場合の挙動は <paramref name="allowDestructiveOnWritebackFailure"/>
    /// で切り替え可能。
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="renameMap"/> のキーが負、または既存エントリ数以上の場合。
    /// 書庫を開いた後、dest へ書き込む前に検出する。
    /// </exception>
    /// <exception cref="ArgumentException">
    /// rename 値がサニタイズ後に空になる場合、または rename 後のパスが他のエントリと衝突する場合。
    /// </exception>
    public void Update(Stream source, Stream dest,
        IReadOnlyDictionary<int, string> renameMap,
        string sourcePassword = null,
        IProgress<Report> progress = null,
        bool leaveSourceOpen = true, bool leaveDestOpen = true,
        bool allowDestructiveOnWritebackFailure = false)
    {
        BeginOperation();
        if (Format == Format.Tar)
            throw new NotSupportedException("Update is not supported for TAR format.");
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(dest);
        Options.Validate(Format);

        if (Options.VolumeSize > 0)
            throw new NotSupportedException("VolumeSize is not supported by Update.");
        if (Options.AtomicSave)
            throw new NotSupportedException("AtomicSave is not supported for Stream output.");

        var sameStream = ReferenceEquals(source, dest);

        if (sameStream && !dest.CanSeek)
            throw new InvalidOperationException(
                "The destination stream must be seekable for in-place update " +
                "(source and dest reference the same stream).");

        Cleanup.Run(() =>
        {
            if (sameStream) UpdateSameStream(dest, sourcePassword, progress, renameMap,
                allowDestructiveOnWritebackFailure);
            else
            {
                using var inStream = new ArchiveStreamReader(source, dispose: false);
                using var outStream = new ArchiveStreamWriter(dest, dispose: false);
                UpdateCore(inStream, outStream, string.Empty,
                    sourcePassword ?? Options.Password, progress, renameMap);
                outStream.Truncate();
            }

            if (Options.FlushToDisk) FileSystemHelper.FlushToDiskIfFileStream(dest);
        }, () =>
        {
            if (sameStream)
            {
                if (!leaveSourceOpen || !leaveDestOpen) source.Dispose();
            }
            else
            {
                Cleanup.DisposeBoth(leaveDestOpen ? null : dest, leaveSourceOpen ? null : source);
            }
        });
    }

    /// <summary>
    /// source と dest が同一 Stream の場合の更新処理 (MemoryStream に組み立ててから書き戻す)。
    /// </summary>
    /// <param name="stream">入力兼出力の Stream。シーク可能であることは呼び出し元で検証済み。</param>
    /// <param name="sourcePassword">ソースアーカイブのパスワード。null の場合は Options.Password。</param>
    /// <param name="progress">進捗を報告するオブジェクト。</param>
    /// <param name="renameMap">保持エントリの rename マップ。</param>
    /// <param name="allowDestructiveOnWritebackFailure">書き戻し失敗時に stream を空にするかどうか。</param>
    /// <remarks>
    /// Stream の Dispose は行わない (所有権の処理は呼び出し元の後始末で一元化している)。
    /// </remarks>
    private void UpdateSameStream(Stream stream, string sourcePassword, IProgress<Report> progress,
        IReadOnlyDictionary<int, string> renameMap, bool allowDestructiveOnWritebackFailure)
    {
        stream.Position = 0L;

        using var outBuffer = new MemoryStream();
        using (var inStream = new ArchiveStreamReader(stream, dispose: false))
        using (var outStream = new ArchiveStreamWriter(outBuffer, dispose: false))
        {
            UpdateCore(inStream, outStream, string.Empty,
                sourcePassword ?? Options.Password, progress, renameMap);
        }

        try
        {
            stream.Position = 0L;
            outBuffer.Position = 0L;
            outBuffer.CopyTo(stream, FileSystemHelper.DefaultBufferSize);
            stream.SetLength(outBuffer.Length);
            stream.Flush();
            stream.Position = 0L;
        }
        catch
        {
            if (allowDestructiveOnWritebackFailure)
            {
                try { stream.SetLength(0L); stream.Flush(); } catch { }
            }
            throw;
        }
    }

    /// <summary>
    /// オブジェクトが使用するリソースを解放する。
    /// </summary>
    /// <param name="disposing">
    /// マネージドリソースとアンマネージドリソースの両方を解放する場合は true；
    /// アンマネージドリソースのみを解放する場合は false。
    /// </param>
    protected override void Dispose(bool disposing)
    {
        if (!disposing)
        {
            SevenZipLibrary.ReleaseFromFinalizerSafe(_lib);

            try
            {
                if (_streamTempDir is not null && Directory.Exists(_streamTempDir))
                    Directory.Delete(_streamTempDir, recursive: true);
            }
            catch { }
            _streamTempDir = null;
            return;
        }

        try
        {
            Cleanup.RunAll("Multiple resources failed to dispose.",
                () => _lib?.Dispose(),
                () =>
                {
                    if (_streamTempDir is not null && Directory.Exists(_streamTempDir))
                        Directory.Delete(_streamTempDir, recursive: true);
                });
        }
        finally
        {
            _streamTempDir = null;
        }
    }

    #endregion

    #region Implementations

    /// <summary>
    /// 破棄済みの場合に <see cref="ObjectDisposedException"/> を投げる。
    /// </summary>
    /// <remarks>
    /// 破棄後に Save / Update を呼ぶと、参照カウントが 0 に落ちて 7z.dll が FreeLibrary 済みの場合に
    /// キャッシュ済み CreateObject 関数ポインタがアンマップ領域へ分岐し、catch 不可の
    /// AccessViolationException でプロセスごと即死する（Save は先に dest を truncate するため
    /// 出力ファイルも失われる）。ArchiveCollection と同じく明示的な例外で早期検出する。
    /// </remarks>
    private void ThrowIfDisposed()
    {
        if (Disposed) throw new ObjectDisposedException(nameof(ArchiveWriter));
    }

    /// <summary>
    /// 既存アーカイブ Stream を開き、UpdatePlan に基づいて更新を実行する。
    /// </summary>
    private void UpdateCore(ArchiveStreamReader inStream, ArchiveStreamWriter outStream,
        string sourceHint, string sourcePassword, IProgress<Report> progress,
        IReadOnlyDictionary<int, string> renameMap = null)
    {
        var inArchive = _lib.GetInArchive(Format);
        object outArchive = null;
        object setProps = null;
        OpenCallback openCb = null;
        UpdateCallback updateCb = null;

        Cleanup.Run(() =>
        {
            openCb = new OpenCallback(sourceHint ?? string.Empty) { Password = new PasswordQuery(sourcePassword) };
            inStream.SetErrorHandler(openCb.ErrorHandler);
            if (Format == Format.Zip && !Options.IsDefaultCodePage()) ApplyCodePage(inArchive);
            var openCode = inArchive.Open(inStream, IntPtr.Zero, openCb);
            if (openCode != 0)
            {
                throw OpenFailure.Classify(openCode,
                    openCb.Exceptions.Count > 0 ? openCb.Exceptions.Pop() : null);
            }

            var existingCount = inArchive.GetSupportedItemCount();

            var existingPaths = new string[existingCount];
            for (var i = 0; i < existingCount; i++)
            {
                existingPaths[i] = (inArchive.GetString((int)i, ItemPropId.Path) ?? string.Empty)
                    .Replace('/', '\\');
            }

            var removeSet = UpdatePlan.CollectRemoveSet(existingPaths, _removeNames);

            var filteredItems = UpdatePlan.KeepLast(FilterItems(_items));

            var planRenameMap = UpdatePlan.NormalizeRenameMap(renameMap, existingCount, SanitizeRelativeName);

            var plan = new UpdatePlan(
                (uint)existingCount,
                idx => existingPaths[(int)idx],
                filteredItems,
                removeSet,
                planRenameMap
            );

            var outArc = _lib.QueryInterface<IOutArchive>(inArchive);
            outArchive = outArc;
            if (outArc is null) throw new InvalidOperationException("Failed to obtain IOutArchive from the opened archive.");

            var setter = CompressionOptionSetter.From(Format, Options);
            var props = _lib.QueryInterface<ISetProperties>(outArc);
            setProps = props;
            setter?.Invoke(props);

            var existingBytes = 0L;
            foreach (var entry in plan.Entries)
            {
                if (!entry.IsNewOrReplaced)
                    existingBytes += (long)inArchive.GetUInt64((int)entry.OriginalIndex, ItemPropId.Size);
            }

            var cb = updateCb = new UpdateCallback(filteredItems, plan, existingBytes, progress)
            {
                Source         = inArchive,
                Password       = Options.Password,
                SourcePassword = sourcePassword,
                OnFileStarted  = RaiseFileCompressing,
                OnFileFinished = RaiseFileCompressed,
            };

            inStream.SetErrorHandler(cb.ErrorHandler);
            outStream.SetErrorHandler(cb.ErrorHandler);

            var code = outArc.UpdateItems(outStream, (uint)plan.TotalCount, cb);

            GC.KeepAlive(cb);
            GC.KeepAlive(inStream);
            GC.KeepAlive(openCb);

            while (openCb.Exceptions.Count > 0)
                cb.CaptureException(openCb.Exceptions.Pop());
            if (code != 0 || cb.HasExceptions) cb.FinishPending();
            cb.ThrowIfError(code);
        }, () => Cleanup.RunAll("Multiple update resources failed to release.",
            () => DisposeCallback(updateCb),
            () => _lib.ReleaseComWrapper(setProps),
            () => _lib.ReleaseComWrapper(outArchive),
            () => inArchive?.Close(),
            () => _lib.ReleaseComWrapper(inArchive),
            () => openCb?.Dispose()));
    }

    /// <summary>
    /// 更新元を開く前に、ZIP のエントリ名の解読に使うコードページを設定する。
    /// </summary>
    private void ApplyCodePage(IInArchive archive)
    {
        ISetProperties setProps = null;
        try
        {
            setProps = _lib.QueryInterface<ISetProperties>(archive);
            if (setProps is null) return;

            var codePage = Options.ResolveCodePage();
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
        finally { _lib.ReleaseComWrapper(setProps); }
    }

    /// <summary>
    /// 新しいアーカイブを Stream に書き込む。
    /// </summary>
    private void SaveAs(ArchiveStreamWriter outStream, IList<RawEntity> src, Format fmt,
        IProgress<Report> progress)
    {
        var cb = new UpdateCallback(src, progress)
        {
            Password       = Options.Password,
            OnFileStarted  = RaiseFileCompressing,
            OnFileFinished = RaiseFileCompressed,
        };

        Cleanup.Run(() =>
        {
            IOutArchive archive = null;
            ISetProperties setProps = null;
            var code = 0;
            Cleanup.Run(() =>
            {
                archive  = _lib.GetOutArchive(fmt);
                setProps = _lib.QueryInterface<ISetProperties>(archive);
                var setter = CompressionOptionSetter.From(fmt, Options);
                setter?.Invoke(setProps);
                outStream.SetErrorHandler(cb.ErrorHandler);
                code = archive.UpdateItems(outStream, (uint)src.Count, cb);
            }, () => Cleanup.RunAll("Multiple archive resources failed to release.",
                () => _lib.ReleaseComWrapper(setProps),
                () => _lib.ReleaseComWrapper(archive)));

            GC.KeepAlive(cb);

            if (code != 0 || cb.HasExceptions) cb.FinishPending();
            cb.ThrowIfError(code);
        }, () => DisposeCallback(cb));
    }

    /// <summary>
    /// コールバックを破棄する。一時コピー用フォルダーを削除できなかった場合は
    /// <see cref="LastTempPath"/> で公開する。
    /// </summary>
    private void DisposeCallback(UpdateCallback callback)
    {
        try { callback?.Dispose(); }
        catch
        {
            if (callback.UndeletedDirectory is not null) LastTempPath = callback.UndeletedDirectory;
            throw;
        }
    }

    /// <summary>
    /// 作成済みのアーカイブファイルを VolumeSize ごとに分割して
    /// basePath.001, basePath.002, ... に書き出す。
    /// </summary>
    /// <param name="sourcePath">分割元のアーカイブファイル。</param>
    /// <param name="basePath">分割後ファイルの基準パス。</param>
    /// <param name="volumeSize">1 ボリュームあたりの最大バイト数。</param>
    /// <param name="flushToDisk">各ボリュームの書き込み完了後にディスクへ同期するかどうか。</param>
    /// <remarks>
    /// 既存 basePath.NNN は上書きし、新しい分割数を超える旧ボリュームは作成完了後に削除する。
    /// </remarks>
    private static void SplitFileIntoVolumes(string sourcePath, string basePath, long volumeSize,
        bool flushToDisk)
    {
        const int bufferSize = FileSystemHelper.DefaultBufferSize;
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(bufferSize);

        var createdVolumes = new List<string>();

        try
        {
            using var src = Io.Open(sourcePath);
            var totalSize = src.Length;
            long copied = 0;
            var index = 1;

            while (copied < totalSize)
            {
                var remaining = totalSize - copied;
                var currentVolumeSize = Math.Min(volumeSize, remaining);
                var volumePath = $"{basePath}.{index:D3}";

                var dir = Io.GetDirectoryName(volumePath);
                if (!string.IsNullOrEmpty(dir)) Io.CreateDirectory(dir);

                using (var dst = Io.Create(volumePath))
                {
                    createdVolumes.Add(volumePath);
                    var written = CopyVolumeExactly(src, dst, buffer, currentVolumeSize);
                    copied += written;
                }
                if (flushToDisk) FileSystemHelper.FlushFile(volumePath);
                index++;
            }
        }
        catch (Exception error)
        {
            List<Exception> cleanupErrors = null;
            foreach (var v in createdVolumes)
            {
                try
                {
                    if (Io.Exists(v)) Io.Delete(v);
                }
                catch (Exception cleanupError) { (cleanupErrors ??= []).Add(cleanupError); }
            }
            if (cleanupErrors is not null)
            {
                cleanupErrors.Insert(0, error);
                throw new AggregateException(
                    "Volume creation and cleanup both failed.", cleanupErrors);
            }
            throw;
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }

        var fullBasePath = Path.GetFullPath(basePath);
        var prefix = Path.GetFileName(fullBasePath) + ".";
        foreach (var path in Io.GetFiles(Path.GetDirectoryName(fullBasePath)))
        {
            if (!VolumeName.IsStale(Path.GetFileName(path), prefix, createdVolumes.Count)) continue;

            if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                continue;
            Io.Delete(path);
        }
    }

    /// <summary>
    /// 指定バイト数をボリュームにコピーする。
    /// </summary>
    internal static long CopyVolumeExactly(Stream source, Stream destination, byte[] buffer, long count)
    {
        long written = 0;
        while (written < count)
        {
            var toRead = (int)Math.Min(buffer.Length, count - written);
            var read = source.Read(buffer, 0, toRead);
            if (read <= 0)
                throw new EndOfStreamException("The source archive ended before the volume was complete.");

            destination.Write(buffer, 0, read);
            written += read;
        }
        return written;
    }

    /// <summary>
    /// 新しい TAR アーカイブを作成して指定したパスに保存する。
    /// </summary>
    /// <param name="dest">書き出し先パス (AtomicSave では tmp パス)。</param>
    /// <param name="src">追加するアイテム。</param>
    /// <param name="progress">進捗を報告するオブジェクト。</param>
    /// <param name="nameSource">
    /// TAR 内包名 (GZip/BZip2/XZ で包む場合の中身の名前) の導出元パス。
    /// null の場合は <paramref name="dest"/> から導出する。AtomicSave のように tmp パスへ
    /// 書き出す場合は最終的な保存先を渡し、非 atomic 保存と同じ内包名にする。
    /// </param>
    private void SaveAsTar(string dest, IList<RawEntity> src, IProgress<Report> progress,
        string nameSource = null)
    {
        var dir = Io.Combine(Io.GetDirectoryName(dest), $"{Guid.NewGuid():N}");
        var tmp = Io.Combine(dir, GetTarName(nameSource ?? dest));

        Cleanup.Run(() =>
        {
            Io.CreateDirectory(Io.GetDirectoryName(tmp));
            using (var tarOut = new ArchiveStreamWriter(Io.Create(tmp)))
            {
                SaveAs(tarOut, src, Format.Tar, progress);
            }

            var m = Options.CompressionMethod;
            if (m == CompressionMethod.BZip2 || m == CompressionMethod.GZip || m == CompressionMethod.XZ)
            {
                var f = new List<RawEntity> { new(tmp, Io.GetFileName(tmp)) };
                using var outStream = new ArchiveStreamWriter(Io.Create(dest));
                SaveAs(outStream, f, m.ToFormat(), progress);
            }
            else
            {
                Io.Move(tmp, dest, true);
            }
        }, () =>
        {
            DeleteTempFile(dir);
        });
    }

    /// <summary>
    /// 指定した情報から TAR アーカイブのファイル名を取得する。
    /// </summary>
    private static string GetTarName(string src)
    {
        var name = Io.GetBaseName(src);
        return name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) ? name : $"{name}.tar";
    }

    /// <summary>
    /// 指定したファイルまたはディレクトリをアーカイブに追加する。
    /// ディレクトリの場合は再帰的に内包するファイル/ディレクトリを追加する。
    /// </summary>
    private void AddRecursive(RawEntity src)
    {
        if (Options.Filter?.Invoke(src) ?? false) return;

        if (!AddItem(src)) return;
        if (!src.IsDirectory) return;

        static RawEntity make(string s, RawEntity e) =>
            new(s, Io.Combine(e.RelativeName, Io.GetFileName(s)));

        List<string> files;
        List<string> directories;
        try
        {
            files       = new List<string>(Io.GetFiles(src.FullName));
            directories = new List<string>(Io.GetDirectories(src.FullName));
        }
        catch (Exception e)
        {
            _items.RemoveAt(_items.Count - 1);
            SkipOrThrow(src, e);
            return;
        }

        foreach (var e in files)
        {
            var entity = make(e, src);
            if (Options.Filter?.Invoke(entity) ?? false) continue;
            AddItem(entity);
        }

        foreach (var e in directories) AddRecursive(make(e, src));
    }

    /// <summary>
    /// アーカイブ内の相対パスをサニタイズする (Zip Slip 生成側対策)。
    /// </summary>
    /// <remarks>
    /// <c>Add(string, name)</c> / <c>Add(Stream, name)</c> /
    /// <c>Update(..., renameMap, ...)</c> の rename 値に共通で適用する。
    /// <c>..</c> / ドライブレター / UNC / 絶対パスは除去される。
    /// </remarks>
    private static string SanitizeRelativeName(string name)
    {
        if (name is null) return null;
        return new SafePath(name)
        {
            AllowParentDirectory  = false,
            AllowDriveLetter      = false,
            AllowCurrentDirectory = false,
            AllowInactivation     = false,
            AllowUnc              = false,
        }.Value;
    }

    /// <summary>
    /// IncludeEmptyDirectories=false のとき、子孫ファイルを持たないディレクトリを除外する
    /// (祖先集合による O(N×depth))。
    /// </summary>
    /// <param name="src">フィルタ対象のアイテム。</param>
    /// <returns>フィルタ後のアイテム。除外が不要な場合は <paramref name="src"/> そのもの。</returns>
    private IList<RawEntity> FilterItems(IList<RawEntity> src)
    {
        if (Options.IncludeEmptyDirectories || src.Count == 0) return src;

        var dirWithChildren = new HashSet<string>(src.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var e in src)
        {
            if (e.IsDirectory) continue;
            var p = e.RelativeName.Replace('/', '\\');
            var sep = p.LastIndexOf('\\');
            while (sep > 0)
            {
                var dir = p.Substring(0, sep);
                if (!dirWithChildren.Add(dir)) break;
                sep = dir.LastIndexOf('\\');
            }
        }

        var result = new List<RawEntity>(src.Count);
        foreach (var e in src)
        {
            if (!e.IsDirectory) { result.Add(e); continue; }

            var dirName = e.RelativeName.Replace('/', '\\').TrimEnd('\\');
            if (dirWithChildren.Contains(dirName)) result.Add(e);
        }
        return result;
    }

    /// <summary>
    /// 指定したファイルまたはディレクトリをアイテムリストに追加する。
    /// </summary>
    private bool AddItem(RawEntity src)
    {
        try
        {
            if ((src.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"Refusing to archive reparse point: '{src.FullName}'.");

            if (!src.IsDirectory)
            {
                try
                {
                    using var stream = Io.Open(src.FullName);
                    ArgumentNullException.ThrowIfNull(stream);
                }
                catch (IOException ex) when (FileSystemHelper.IsFileLocked(ex))
                {
                    using var stream = Io.Open(src.FullName,
                        FileShare.ReadWrite | FileShare.Delete);
                }
            }
            _items.Add(src);
            return true;
        }
        catch (Exception e)
        {
            SkipOrThrow(src, e);
            return false;
        }
    }

    /// <summary>
    /// Add 時にアクセスできなかったアイテムを、設定に従ってスキップ通知するか例外にする。
    /// </summary>
    /// <param name="src">対象アイテム。</param>
    /// <param name="error">原因となった例外。</param>
    /// <exception cref="AccessException">
    /// <see cref="CompressionOption.SkipInaccessibleFiles"/> が false の場合。
    /// </exception>
    /// <remarks>
    /// SkipInaccessibleFiles は Add 時点の判定だけに使う。保存中の I/O 失敗をこの経路で
    /// スキップへ変換してはならない (UpdateCallback 側は失敗として Exceptions に積む)。
    /// </remarks>
    private void SkipOrThrow(RawEntity src, Exception error)
    {
        if (Options?.SkipInaccessibleFiles != true) throw new AccessException(src.RawName, error);

        FileSkipped?.Invoke(this, new FileSkippedEventArgs
        {
            FullName     = src.FullName,
            RelativeName = src.RelativeName,
            Reason       = error,
        });
    }

    /// <summary>
    /// FileCompressing / FileCompressed イベントを発火するヘルパー。
    /// </summary>
    private void RaiseFileCompressing(ArchiveFileEventArgs args) =>
        FileCompressing?.Invoke(this, args);

    private void RaiseFileCompressed(ArchiveFileEventArgs args) =>
        FileCompressed?.Invoke(this, args);

    /// <summary>
    /// 操作開始時に <see cref="LastBackupPath"/> をクリアする。
    /// </summary>
    /// <remarks>
    /// <see cref="LastBackupPath"/> の契約は「今回の操作で生成された .bak、無ければ null」だが、
    /// .bak を作らない経路 (非 Atomic な Save) や操作中の例外では <see cref="SetBackupPath"/> が
    /// 呼ばれず、前回操作の値が残って契約を破る。呼び出し側が「今回の失敗の .bak」と
    /// 誤認して 1 世代古いアーカイブから復元する事故につながるため、開始時にクリアする。
    /// ファイル自体は削除せず <see cref="BackupPaths"/> 履歴にも残すので、
    /// 過去の .bak は引き続き検出・クリーンアップできる。
    /// </remarks>
    private void ResetLastBackupPath() => LastBackupPath = null;

    /// <summary>
    /// Save / Update の全公開入口で最初に行う共通前処理。
    /// </summary>
    /// <remarks>
    /// <see cref="LastTempPath"/> (正常完了時は null) と <see cref="LastBackupPath"/>
    /// (今回の操作で生成された .bak、無ければ null) は「今回の操作の値」を表す契約のため、
    /// 検証・空き容量チェック・Stream 系 API を含むどの経路で失敗・完了しても前回操作の値が
    /// 残らないよう、何よりも先にリセットする。以前は一部経路 (非 atomic Save、Stream 系 API、
    /// 空き容量チェックの失敗) でリセットされず、呼び出し側が前回の tmp / .bak を
    /// 「今回の失敗の残骸」と誤認しうる状態だった。
    /// </remarks>
    private void BeginOperation()
    {
        ThrowIfDisposed();
        LastTempPath = null;
        ResetLastBackupPath();
    }

    /// <summary>
    /// 作業用 tmp ファイルを削除する。削除に失敗した場合は <see cref="LastTempPath"/> で公開する。
    /// </summary>
    /// <param name="path">削除する tmp ファイルのパス。</param>
    /// <remarks>
    /// 失敗は呼び出し元へ再スローする (Cleanup.Run が本処理の例外と集約する)。
    /// 呼び出し側は catch で LastTempPath を参照して手動削除できる。
    /// </remarks>
    private void DeleteTempFile(string path)
    {
        try
        {
            if (Io.Exists(path)) Io.Delete(path);
        }
        catch
        {
            LastTempPath = path;
            throw;
        }
    }

    /// <summary>
    /// ファイルを移動 (同一ボリューム内の rename) し、移動の成否を実体で判定する。
    /// </summary>
    /// <param name="src">移動元のパス。</param>
    /// <param name="dest">移動先のパス (存在しないこと)。</param>
    /// <remarks>
    /// <para>
    /// <see cref="Io.Move(string, string, bool)"/> は rename 成功後に作成日時・更新日時・属性を
    /// 再設定し、その段階で例外を投げうる。呼び出し元の rollback は「例外 = 未移動」と
    /// 解釈するため、そのまま伝播すると実際には成功した移動を失敗と誤報告し、
    /// 不要な復元 (既に dest が存在するため失敗 → ArchiveUpdateException) や、
    /// 退避済み .bak が <see cref="LastBackupPath"/> に載らない状態を招く。
    /// </para>
    /// <para>
    /// 例外発生後に「移動元が消え、移動先が存在する」なら rename 自体は完了しているとみなして
    /// 成功扱いにする。同一ボリュームの rename はタイムスタンプと属性を保持するため、
    /// 再設定の失敗で内容・メタデータは失われない。判定できない場合は元の例外を伝播する。
    /// </para>
    /// </remarks>
    private static void MoveFile(string src, string dest)
    {
        try { Io.Move(src, dest, false); }
        catch when (HasMoved(src, dest)) { }
    }

    /// <summary>
    /// 移動が実体として完了しているかどうかを判定する (例外フィルター用、例外を投げない)。
    /// </summary>
    private static bool HasMoved(string src, string dest)
    {
        try { return !Io.Exists(src) && Io.Exists(dest); }
        catch { return false; }
    }

    /// <summary>
    /// 保存完了後のバックアップ保持・削除と追跡情報の更新を行う。
    /// </summary>
    /// <param name="backup">今回生成したバックアップ。生成しなかった場合は null。</param>
    private void CompleteBackup(string backup)
    {
        if (backup is null || Options.KeepBackupOnUpdate)
        {
            SetBackupPath(backup);
            return;
        }

        try
        {
            Io.Delete(backup);
            SetBackupPath(null);
        }
        catch
        {
            SetBackupPath(backup);
            throw;
        }
    }

    /// <summary>
    /// 新しい .bak パスを設定する共通ヘルパー。
    /// 前回値が残っていれば自動削除し、<see cref="LastBackupPath"/> と <see cref="BackupPaths"/> 履歴を更新する。
    /// </summary>
    /// <param name="backup">今回生成した .bak パス。null の場合は「.bak なし」を表す。</param>
    /// <remarks>
    /// <paramref name="backup"/> が null の場合は「.bak なし」として LastBackupPath をクリアするのみ。
    /// 前回値の自動削除に失敗した場合は BackupPaths に残り続けるため、呼び出し側がクリーンアップ可能。
    /// </remarks>
    private void SetBackupPath(string backup)
    {
        var previous = _lastActualBackup;
        LastBackupPath = backup;
        if (backup is not null)
        {
            _backupPaths.Add(backup);
            _lastActualBackup = backup;
        }

        if (previous is not null && previous != backup)
        {
            if (Io.Exists(previous)) Io.Delete(previous);
            _backupPaths.Remove(previous);
        }

        if (backup is null && previous is not null && !Io.Exists(previous)) _lastActualBackup = null;
    }

    #endregion

    #region Fields
    private readonly SevenZipLibrary.Lease _lib;
    private readonly List<RawEntity> _items = [];
    private readonly HashSet<string> _removeNames = new(StringComparer.OrdinalIgnoreCase);
    private string _streamTempDir;
    private readonly List<string> _backupPaths = [];
    private string _lastActualBackup;
    #endregion
}
