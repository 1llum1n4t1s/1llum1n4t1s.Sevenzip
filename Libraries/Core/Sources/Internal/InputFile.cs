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
using System.IO;
using System.Runtime.InteropServices;
namespace Cube.FileSystem.SevenZip;

/// <summary>
/// 書庫へ取り込む入力ファイルの検証付きオープンと、一時ファイル名の生成を行う。
/// </summary>
internal static partial class InputFile
{
    #region Methods

    /// <summary>
    /// GUID を前置した一時ファイル名を返す。
    /// </summary>
    /// <param name="name">元のファイル名。</param>
    /// <returns>1 要素の上限 (255 文字) に収まる一時ファイル名。</returns>
    /// <remarks>
    /// 上限を超える場合は元の名前の先頭側を切り詰め、拡張子側を残す。サロゲートペアは分断しない。
    /// </remarks>
    internal static string ToTempName(string name)
    {
        var prefix = $"{Guid.NewGuid():N}_";
        var start  = Math.Max(0, prefix.Length + name.Length - MaxNameLength);
        if (start > 0 && start < name.Length && char.IsLowSurrogate(name[start])) start++;
        return prefix + name[start..];
    }

    /// <summary>
    /// 入力ファイルを開き、パスの実体 (再解析ポイントを辿らない) と同じファイルであることを検証する。
    /// </summary>
    /// <param name="path">開くファイルのパス。</param>
    /// <param name="share">共有モード。null の場合は <see cref="Io.Open(string)"/> の既定 (FileShare.Read)。</param>
    /// <returns>検証済みの読み取りストリーム。</returns>
    /// <exception cref="IOException">
    /// パスが再解析ポイント・ディレクトリになっている、または開いたファイルがパスの実体と異なる場合。
    /// </exception>
    /// <remarks>
    /// <para>
    /// 開く処理自体は <see cref="Io"/> 抽象を通し (テストの I/O 差し替えと共有違反判定を維持)、
    /// その後 <c>FILE_FLAG_OPEN_REPARSE_POINT</c> でパスの末端そのものを開いて
    /// (1) 再解析ポイント・ディレクトリでないこと、(2) ボリュームシリアル番号とファイル ID が
    /// 開いたストリームと一致すること、を確認する。(2) により「開いた時点はリンクで、検査時点で
    /// 実ファイルへ戻された」といった差し替え競合も検出できる。
    /// </para>
    /// <para>
    /// 検出は保存の失敗として扱う (呼び出し元の Run が Exceptions に積む)。
    /// <see cref="CompressionOption.SkipInaccessibleFiles"/> は Add 時点の設定であり、
    /// 保存中の検出を黙示スキップへ変換しない。
    /// </para>
    /// <para>
    /// 制約: 検証対象はパスの末端要素だけで、途中のディレクトリがジャンクションへ
    /// 差し替えられた場合は検出しない (Add のルートを保持していないため、
    /// どこまでが追加元ツリーかを判定できない)。
    /// </para>
    /// </remarks>
    internal static FileStream OpenVerified(string path, FileShare? share)
    {
        var stream = share is { } s ? Io.Open(path, s) : Io.Open(path);
        try
        {
            ThrowIfRedirected(stream, path);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 開いたストリームが、パスの末端 (再解析ポイントを辿らない) と同一の通常ファイルかを検証する。
    /// </summary>
    private static void ThrowIfRedirected(FileStream stream, string path)
    {
        var full = Path.GetFullPath(path);
        using var probe = Kernel32.NativeMethods.CreateFile(
            FileSystemHelper.ToExtendedPath(full),
            FileReadAttributes,
            FileShareAll,
            IntPtr.Zero,
            OpenExisting,
            FileFlagOpenReparsePoint | FileFlagBackupSemantics,
            IntPtr.Zero);
        if (probe.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            throw new IOException($"Failed to verify the file to archive: '{full}'.",
                HResultFromWin32(error));
        }

        if (!Native.GetFileInformationByHandle(probe, out var expected))
            throw new IOException($"Failed to query the file to archive: '{full}'.",
                HResultFromWin32(Marshal.GetLastPInvokeError()));

        var attributes = (FileAttributes)expected.FileAttributes;
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"Refusing to archive reparse point: '{full}'.");
        if ((attributes & FileAttributes.Directory) != 0)
            throw new IOException($"Refusing to archive '{full}' because it was replaced by a directory after it was added.");

        if (!Native.GetFileInformationByHandle(stream.SafeFileHandle, out var actual))
            throw new IOException($"Failed to query the opened file: '{full}'.",
                HResultFromWin32(Marshal.GetLastPInvokeError()));

        if (expected.VolumeSerialNumber != actual.VolumeSerialNumber ||
            expected.FileIndexHigh      != actual.FileIndexHigh ||
            expected.FileIndexLow       != actual.FileIndexLow)
        {
            throw new IOException(
                $"Refusing to archive '{full}' because the opened file is not the file at that path " +
                "(it may have been replaced by a link after it was added).");
        }
    }

    /// <summary>
    /// Win32 エラーコードを HRESULT に変換する (FileSystemHelper.IsFileLocked の判定と揃える)。
    /// </summary>
    private static int HResultFromWin32(int error) =>
        error <= 0 ? unchecked((int)0x80004005) : unchecked((int)(0x80070000u | (uint)(error & 0xFFFF)));

    /// <summary>
    /// 入力ファイルの同一性検証に使う Win32 API。
    /// </summary>
    /// <remarks>
    /// CreateFile は共有の <see cref="Kernel32.NativeMethods.CreateFile"/> を使い、ここでは
    /// ファイル ID 取得 (GetFileInformationByHandle) だけを宣言する。
    /// </remarks>
    private static partial class Native
    {
        /// <summary>BY_HANDLE_FILE_INFORMATION 構造体。</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct ByHandleFileInformation
        {
            public uint FileAttributes;
            public uint CreationTimeLow;
            public uint CreationTimeHigh;
            public uint LastAccessTimeLow;
            public uint LastAccessTimeHigh;
            public uint LastWriteTimeLow;
            public uint LastWriteTimeHigh;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        /// <summary>
        /// 開いたハンドルの属性・ボリュームシリアル番号・ファイル ID を取得する。
        /// </summary>
        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetFileInformationByHandle(
            Microsoft.Win32.SafeHandles.SafeFileHandle file,
            out ByHandleFileInformation information);
    }

    #endregion

    #region Fields
    private const int MaxNameLength = 255;
    private const uint FileReadAttributes       = 0x00000080;
    private const uint FileShareAll             = 0x00000001 | 0x00000002 | 0x00000004;
    private const uint OpenExisting             = 3;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint FileFlagBackupSemantics  = 0x02000000;
    #endregion
}
