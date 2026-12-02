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
using System.Collections.Generic;
using System.Runtime.ExceptionServices;

namespace Cube.FileSystem.SevenZip;

/// <summary>
/// 本処理と後始末をともに実行し、複数の失敗を取りこぼさず集約する。
/// </summary>
internal static class Cleanup
{
    #region Methods

    /// <summary>
    /// 本処理とクリーンアップを両方実行し、双方が失敗した場合も両方の例外を返す。
    /// </summary>
    /// <param name="action">本処理。</param>
    /// <param name="cleanup">本処理の成否にかかわらず実行する後始末。</param>
    /// <remarks>
    /// 片方だけが失敗した場合は、その例外を元のスタックトレースのまま再スローする。
    /// 両方失敗した場合は、本処理、後始末の順に <see cref="AggregateException"/> へ格納する。
    /// </remarks>
    internal static void Run(Action action, Action cleanup)
    {
        Exception actionError = null;
        try { action(); }
        catch (Exception e) { actionError = e; }

        Exception cleanupError = null;
        try { cleanup(); }
        catch (Exception e) { cleanupError = e; }

        if (actionError is not null && cleanupError is not null)
            throw new AggregateException("The operation and its cleanup both failed.",
                actionError, cleanupError);
        if (actionError is not null) ExceptionDispatchInfo.Capture(actionError).Throw();
        if (cleanupError is not null) ExceptionDispatchInfo.Capture(cleanupError).Throw();
    }

    /// <summary>
    /// 2 本のストリームを必ず両方破棄し、複数の失敗を集約する。
    /// </summary>
    /// <param name="first">先に破棄する対象。null は無視する。</param>
    /// <param name="second">次に破棄する対象。null は無視する。</param>
    internal static void DisposeBoth(IDisposable first, IDisposable second)
    {
        List<Exception> errors = null;
        try { first?.Dispose(); }
        catch (Exception e) { (errors ??= []).Add(e); }
        try { second?.Dispose(); }
        catch (Exception e) { (errors ??= []).Add(e); }

        if (errors is { Count: 1 }) ExceptionDispatchInfo.Capture(errors[0]).Throw();
        if (errors is { Count: > 1 }) throw new AggregateException("Multiple streams failed to dispose.", errors);
    }

    /// <summary>
    /// 全ての後始末を実行し、複数失敗時は例外を集約する。
    /// </summary>
    /// <param name="message">複数失敗時の <see cref="AggregateException"/> のメッセージ。</param>
    /// <param name="actions">順に実行する後始末。</param>
    internal static void RunAll(string message, params Action[] actions)
    {
        List<Exception> errors = null;
        foreach (var action in actions)
        {
            try { action(); }
            catch (Exception e) { (errors ??= []).Add(e); }
        }

        if (errors is { Count: 1 }) ExceptionDispatchInfo.Capture(errors[0]).Throw();
        if (errors is { Count: > 1 }) throw new AggregateException(message, errors);
    }

    #endregion
}
