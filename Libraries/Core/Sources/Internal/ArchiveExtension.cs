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
using System.IO;
using System.Runtime.InteropServices;
namespace Cube.FileSystem.SevenZip;

/// <summary>
/// IInArchive インターフェースの拡張メソッドを提供する。
/// </summary>
/// <remarks>
/// 7-zip の GetProperty は PropVariant 経由でデータを返すため、
/// ボックス化の回避やネイティブバッファの解放を拡張メソッドとして集約する。
/// </remarks>
internal static class ArchiveExtension
{
    #region Methods

    /// <summary>
    /// 文字列プロパティを取得し、PropVariant のネイティブバッファ（BSTR）を解放する。
    /// </summary>
    /// <param name="src">7-zip コアオブジェクト。</param>
    /// <param name="index">アーカイブ内のインデックス。</param>
    /// <param name="pid">取得するプロパティ ID。</param>
    /// <returns>文字列値；存在しない場合は null。</returns>
    /// <remarks>
    /// PropVariant.Object は VT_BSTR の COM メモリを解放しないため、
    /// このメソッドは pv.Clear() を呼び出して確実にメモリを解放する。
    /// </remarks>
    public static string GetString(this IInArchive src, int index, ItemPropId pid)
    {
        var pv = new PropVariant();
        src.GetProperty((uint)index, pid, ref pv);
        var obj = pv.Object;
        pv.Clear();
        return obj as string;
    }

    /// <summary>
    /// ボックス化を回避して uint 値を直接取得する。
    /// </summary>
    /// <param name="src">7-zip コアオブジェクト。</param>
    /// <param name="index">アーカイブ内のインデックス。</param>
    /// <param name="pid">取得するプロパティ ID。</param>
    /// <returns>uint 値；型が一致しない場合は default(uint)。</returns>
    public static uint GetUInt32(this IInArchive src, int index, ItemPropId pid)
    {
        var pv = new PropVariant();
        src.GetProperty((uint)index, pid, ref pv);
        var dest = pv.VarType == VarEnum.VT_UI4 || pv.VarType == VarEnum.VT_UINT
            ? pv.GetUInt32() : default;
        pv.Clear();
        return dest;
    }

    /// <summary>
    /// ボックス化を回避して bool 値を直接取得する。
    /// </summary>
    /// <param name="src">7-zip コアオブジェクト。</param>
    /// <param name="index">アーカイブ内のインデックス。</param>
    /// <param name="pid">取得するプロパティ ID。</param>
    /// <returns>bool 値；型が一致しない場合は false。</returns>
    public static bool GetBool(this IInArchive src, int index, ItemPropId pid)
    {
        var pv = new PropVariant();
        src.GetProperty((uint)index, pid, ref pv);
        var dest = pv.VarType == VarEnum.VT_BOOL && pv.GetBool();
        pv.Clear();
        return dest;
    }

    /// <summary>
    /// ボックス化を回避して ulong 値を直接取得する。
    /// </summary>
    /// <param name="src">7-zip コアオブジェクト。</param>
    /// <param name="index">アーカイブ内のインデックス。</param>
    /// <param name="pid">取得するプロパティ ID。</param>
    /// <returns>ulong 値；型が一致しない場合は default(ulong)。</returns>
    public static ulong GetUInt64(this IInArchive src, int index, ItemPropId pid)
    {
        var pv = new PropVariant();
        src.GetProperty((uint)index, pid, ref pv);
        var dest = pv.VarType == VarEnum.VT_UI8 ? pv.GetUInt64() :
                   pv.VarType == VarEnum.VT_UI4 ? pv.GetUInt32() : 0UL;
        pv.Clear();
        return dest;
    }

    /// <summary>
    /// アーカイブ項目数を、公開コレクションで表現可能な範囲へ検証して取得する。
    /// </summary>
    public static int GetSupportedItemCount(this IInArchive src) =>
        ToSupportedItemCount(src.GetNumberOfItems());

    /// <summary>
    /// 7-Zip の uint 項目数を CLR 配列・IReadOnlyList が扱える int へ変換する。
    /// </summary>
    internal static int ToSupportedItemCount(uint count)
    {
        if (count > int.MaxValue)
            throw new InvalidDataException(
                $"The archive contains {count} items, exceeding the supported limit of {int.MaxValue}.");
        return (int)count;
    }

    /// <summary>
    /// ボックス化を回避して DateTime 値を直接取得する。
    /// </summary>
    /// <param name="src">7-zip コアオブジェクト。</param>
    /// <param name="index">アーカイブ内のインデックス。</param>
    /// <param name="pid">取得するプロパティ ID。</param>
    /// <returns>DateTime 値；VT_FILETIME でない場合は default(DateTime)。</returns>
    public static DateTime GetDateTime(this IInArchive src, int index, ItemPropId pid)
    {
        var pv = new PropVariant();
        src.GetProperty((uint)index, pid, ref pv);
        var dest = pv.GetFileTime();
        pv.Clear();
        return dest;
    }

    /// <summary>
    /// 指定したインデックスのパスを取得する。
    /// </summary>
    /// <param name="src">7-zip コアオブジェクト。</param>
    /// <param name="index">アーカイブ内のターゲットインデックス。</param>
    /// <param name="path">アーカイブファイルのパス。</param>
    /// <returns>指定したインデックスのパス。</returns>
    /// <remarks>
    /// TAR ファイルはパス情報を取得できないため、アーカイブファイル名の
    /// 拡張子を .tar に変更したものをパスとして使用する。
    /// </remarks>
    public static string GetPath(this IInArchive src, int index, string path)
    {
        var dest = src.GetString(index, ItemPropId.Path);
        if (dest.HasValue()) return dest;

        var tmp = Io.GetBaseName(path);

        if (!Io.GetFileName(tmp).HasValue())
            return index == 0 ? NoNameEntry : $"{NoNameEntry}({index})";
        var fmt = FormatFactory.FromExtension(Io.GetExtension(tmp));
        var name = index == 0 ? Io.GetFileName(tmp) : $"{Io.GetFileName(tmp)}({index})";
        if (fmt != Format.Unknown) return name;

        var ext = Io.GetExtension(path).ToLowerInvariant();
        var tar  = ext == ".tb2" || ext == ".tbz2" ||
                   ext.Length == 4 && ext[0] == '.' && ext[1] == 't' && ext[3] == 'z';
        return tar ? $"{name}.tar" : name;
    }

    #endregion

    #region Fields

    /// <summary>
    /// パスを持たず、アーカイブ名からも名前を導出できないエントリに与える既定名。
    /// </summary>
    /// <remarks>
    /// Windows のファイル名として有効で、SafePath のサニタイズで変化しない文字だけで構成する。
    /// </remarks>
    internal const string NoNameEntry = "[No name]";

    #endregion
}
