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
namespace Cube.FileSystem.SevenZip;

///
/// ArchiveEntity
///
/// <summary>
/// Represents an item in the archive.
/// </summary>
///
[Serializable]
public class ArchiveEntity : Entity
{
    #region Constructors

    ///
    /// ArchiveEntity
    ///
    /// <summary>
    /// Initializes a new instance of the ArchiveEntity class with the
    /// specified arguments.
    /// </summary>
    ///
    /// <param name="src">Source object.</param>
    ///
    /// <remarks>
    /// 派生クラス（例: ZipArchiveEntity）からも呼び出せるよう internal とする。
    /// src は本メソッド内で Dispose される。
    /// </remarks>
    ///
    internal ArchiveEntity(ArchiveEntitySource src) : base(src, false)
    {
        try
        {
            Index     = src.Index;
            Crc       = src.Crc;
            Encrypted = src.Encrypted;

            IsUnicodeText = ComputeIsUnicodeText(src.RawName, FullName);
        }
        finally { src.Dispose(); }
    }

    #endregion

    #region Properties

    ///
    /// Index
    ///
    /// <summary>
    /// Gets the index in the archive.
    /// </summary>
    ///
    public int Index { get; }

    ///
    /// Crc
    ///
    /// <summary>
    /// Gets the CRC value of the item.
    /// </summary>
    ///
    public uint Crc { get; }

    ///
    /// Encrypted
    ///
    /// <summary>
    /// Gets the value indicating whether the archive is encrypted.
    /// </summary>
    ///
    public bool Encrypted { get; }

    ///
    /// IsUnicodeText
    ///
    /// <summary>
    /// エントリ名が Unicode として正しくデコードされているかどうかを示すヒューリスティック値。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>重要:</b> これは ZIP の general purpose bit 11 (Language encoding flag) の
    /// 厳密な値では**ありません**。7z.dll がエントリ名をデコードした結果を基にした
    /// **ヒューリスティック判定** です。以下のいずれかに該当する場合 false を返します:
    /// </para>
    /// <list type="bullet">
    /// <item><description>FullName に U+FFFD (REPLACEMENT CHARACTER) が含まれる</description></item>
    /// <item><description>RawName が U+FFFD を含む</description></item>
    /// </list>
    /// <para>
    /// false の場合、<see cref="ArchiveOption.Encoding"/> を Shift_JIS などに
    /// 変更して <see cref="ArchiveReader"/> を再オープンすると正しく読める可能性が高い。
    /// </para>
    /// <para>
    /// <b>既知の制限:</b> OEM エンコードのエントリでも ASCII 範囲のみなら U+FFFD を
    /// 生まないため、このプロパティが true を返しても「bit 11 が立っていた (UTF-8)」
    /// ことは保証されません。厳密な bit 11 値が必要な場合は ZIP バイナリを直接読んで
    /// ください。
    /// </para>
    /// </remarks>
    ///
    public bool IsUnicodeText { get; }

    #endregion

    #region Implementations

    /// <summary>
    /// 名前が Unicode として整合的にデコードされているかのヒューリスティック判定。
    /// </summary>
    private static bool ComputeIsUnicodeText(string rawName, string fullName)
    {
        if (string.IsNullOrEmpty(fullName)) return true;

        if (fullName.Contains('\uFFFD')) return false;

        if (string.IsNullOrEmpty(rawName)) return true;

        return !rawName.Contains('\uFFFD');
    }

    #endregion
}
