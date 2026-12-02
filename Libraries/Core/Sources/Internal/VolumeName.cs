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
using System.Globalization;

namespace Cube.FileSystem.SevenZip;

/// <summary>
/// 分割ボリューム (basePath.001, basePath.002, ...) の名前に関する判断を提供する。
/// </summary>
internal static class VolumeName
{
    #region Methods

    /// <summary>
    /// ファイル名が、今回作成した分割数を超える旧ボリュームの名前かどうかを判定する。
    /// </summary>
    /// <param name="fileName">ディレクトリ内のファイル名 (パスを含まない)。</param>
    /// <param name="prefix">基準ファイル名に "." を付けた接頭辞。大文字小文字は区別しない。</param>
    /// <param name="createdCount">今回作成したボリューム数。</param>
    /// <returns>
    /// 接頭辞の後が 3 桁以上の正規形 (D3 書式と一致する数字) で、その値が
    /// <paramref name="createdCount"/> を超えるとき true。
    /// </returns>
    /// <remarks>
    /// 類似名 (符号・空白・桁区切りを含む、先頭 0 が余分な "0001" など) は旧ボリュームとみなさない。
    /// ディレクトリやリンクの除外は属性が必要なため呼び出し側で行う。
    /// </remarks>
    internal static bool IsStale(string fileName, string prefix, int createdCount)
    {
        if (!fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        var suffix = fileName.Substring(prefix.Length);
        return int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var number) &&
               number > createdCount &&
               suffix == number.ToString("D3", CultureInfo.InvariantCulture);
    }

    #endregion
}
