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
using System.Runtime.InteropServices;

namespace Cube.FileSystem.SevenZip;

/// <summary>
/// IInArchive.Open が失敗 (非 S_OK) を返したときの、利用者へ通知する例外の分類を提供する。
/// ArchiveReader と ArchiveWriter (更新元の読み取り) で共有する。
/// </summary>
internal static class OpenFailure
{
    #region Methods

    /// <summary>
    /// Open の戻り値とコールバックが捕捉した例外から、投げるべき例外を決める。
    /// </summary>
    /// <param name="code">IInArchive.Open の戻り値 (0 以外)。</param>
    /// <param name="callbackError">
    /// コールバックが積んだ例外。無ければ null。純粋な利用者キャンセルでは積まれない。
    /// </param>
    /// <returns>投げるべき例外。</returns>
    /// <remarks>
    /// 分類の優先順は、コールバックの例外 (EncryptionException は型を保つ。それ以外は HeadersError)、
    /// Cancel (-2) の OperationCanceledException、S_FALSE 等の正値の IsNotArc、
    /// 負の HRESULT の UnknownError (実 HRESULT に対応する例外を内包) とする。
    /// </remarks>
    internal static Exception Classify(int code, Exception callbackError)
    {
        if (callbackError is EncryptionException) return callbackError;
        if (callbackError is not null) return new SevenZipException(SevenZipCode.HeadersError, callbackError);
        if (code == (int)SevenZipCode.Cancel) return new OperationCanceledException();
        if (code > 0) return new SevenZipException(SevenZipCode.IsNotArc);
        return new SevenZipException(SevenZipCode.UnknownError,
            Marshal.GetExceptionForHR(code) ??
            new COMException($"IInArchive.Open failed. HRESULT: 0x{code:X8}", code));
    }

    #endregion
}
