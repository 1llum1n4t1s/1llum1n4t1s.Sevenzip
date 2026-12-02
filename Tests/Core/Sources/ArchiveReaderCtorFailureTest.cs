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
using Cube.Tests.Fixtures;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// ArchiveReader のコンストラクタが失敗したときの通知とクリーンアップを検証する。
/// </summary>
/// <remarks>
/// 旧実装は ctor 失敗時に取得済みリソースを解放せず throw していたため、
/// (1) FileStream・COM ラッパー・ライブラリ参照カウントが GC までリークし、
/// (2) 孤児化したインスタンスの finalizer が先に finalize 済みの ComObject (IInArchive) の
///     Close() を呼んで ObjectDisposedException → finalizer スレッド未処理例外 →
///     プロセスクラッシュを引き起こしていた (Lhamiel テストスイートで再現・実測)。
/// 7-Zip 26.x では、パスワード無しや誤ったパスワードでのヘッダー暗号化書庫のオープン失敗は
/// IsNotArc (S_FALSE) で通知される。
/// </remarks>
[TestFixture]
internal class ArchiveReaderCtorFailureTest : FileFixture
{
    #region Failures

    /// <summary>パスワード無しのヘッダー暗号化書庫は、IsNotArc の SevenZipException になる。</summary>
    [Test]
    public void AHeaderEncryptedArchiveWithoutAPassword_IsRejectedAsNotAnArchive()
    {
        var src = Copy("PasswordHeader.7z");

        var error = Assert.Throws<SevenZipException>(() => { using var r = new ArchiveReader(src); });

        Assert.That(error.Code, Is.EqualTo(SevenZipCode.IsNotArc));
    }

    /// <summary>壊れた書庫 (ヘッダーまで届かない 7z) は、IsNotArc の SevenZipException になる。</summary>
    [Test]
    public void ABrokenArchive_IsRejectedAsNotAnArchive()
    {
        using var src = new MemoryStream(BrokenSevenZip());

        var error = Assert.Throws<SevenZipException>(() => { using var r = new ArchiveReader(src); });

        Assert.That(error.Code, Is.EqualTo(SevenZipCode.IsNotArc));
    }

    /// <summary>パスワードの問い合わせが例外を投げると、HeadersError に包み、元の例外を内包する。</summary>
    [Test]
    public void AThrowingPasswordQuery_IsWrappedAsAHeadersError()
    {
        var src      = Copy("PasswordHeader.7z");
        var expected = new InvalidOperationException("query failure");

        var error = Assert.Throws<SevenZipException>(() =>
        {
            using var r = new ArchiveReader(src, new Query<string>(_ => throw expected));
        });

        Assert.That((error.Code, error.InnerException), Is.EqualTo((SevenZipCode.HeadersError, (Exception)expected)));
    }

    #endregion

    #region Cleanup

    /// <summary>失敗した ctor は、開いたファイルのハンドルを同期的に解放する。</summary>
    [Test]
    public void AFailedOpenOfAFile_ReleasesTheFileHandle()
    {
        var src = Copy("PasswordHeader.7z");
        Assert.Throws<SevenZipException>(() => { using var r = new ArchiveReader(src); });

        // 失敗直後に排他アクセスできる = ハンドルが解放されている
        Assert.That(() =>
        {
            using var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.None);
        }, Throws.Nothing);
    }

    /// <summary>失敗した ctor は、所有権を受け取った Stream を閉じる。</summary>
    [Test]
    public void AFailedOpenOfAnOwnedStream_ClosesTheStream()
    {
        using var src = new MemoryStream(BrokenSevenZip());
        Assert.Throws<SevenZipException>(() => { using var r = new ArchiveReader(src, leaveOpen: false); });

        Assert.That(src.CanRead, Is.False);
    }

    /// <summary>失敗した ctor は、呼び出し側が所有する Stream を閉じない。</summary>
    [Test]
    public void AFailedOpenOfABorrowedStream_KeepsTheStreamOpen()
    {
        using var src = new MemoryStream(BrokenSevenZip());
        Assert.Throws<SevenZipException>(() => { using var r = new ArchiveReader(src, leaveOpen: true); });

        Assert.That(src.CanRead, Is.True);
    }

    /// <summary>
    /// 失敗を繰り返した後に finalizer を強制実行しても、finalizer スレッドの未処理例外 (プロセスクラッシュ) は起きない。
    /// </summary>
    /// <remarks>
    /// 失敗した ctor が自身を Dispose して finalizer を抑止していることの観測である。
    /// 孤児が残ると finalizer がここで走り、旧実装では未処理例外でプロセスごと落ちた。
    /// </remarks>
    [Test]
    public void RepeatedFailures_DoNotCrashTheFinalizerThread()
    {
        var src = Copy("PasswordHeader.7z");
        var unhandled = new List<object>();
        void Record(object sender, UnhandledExceptionEventArgs e) => unhandled.Add(e.ExceptionObject);

        AppDomain.CurrentDomain.UnhandledException += Record;
        try
        {
            for (var i = 0; i < 5; i++)
            {
                Assert.Throws<SevenZipException>(() => { using var r = new ArchiveReader(src); });
            }
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
        finally { AppDomain.CurrentDomain.UnhandledException -= Record; }

        Assert.That(unhandled, Is.Empty);
    }

    /// <summary>失敗の後でも、正しいパスワードでヘッダー暗号化書庫を開ける。</summary>
    [Test]
    public void AfterAFailure_TheSameArchiveOpensWithThePassword()
    {
        var src = Copy("PasswordHeader.7z");
        Assert.Throws<SevenZipException>(() => { using var r = new ArchiveReader(src); });

        using var reader = new ArchiveReader(src, "password");

        Assert.That(reader.Items.Select(e => e.FullName),
            Is.EqualTo(new[] { "Password", @"Password\Second.txt", @"Password\First.txt" }));
    }

    #endregion

    #region Helpers

    /// <summary>共有資材を排他オープンすると他のテストと競合するため、作業用にコピーして返す。</summary>
    private string Copy(string filename)
    {
        var dest = Get(TestContext.CurrentContext.Test.Name, filename);
        Io.CreateDirectory(Io.GetDirectoryName(dest));
        File.Copy(GetSource(filename), dest, overwrite: true);
        return dest;
    }

    /// <summary>ヘッダーまで届かない (半分で切れた) 7z のバイト列を返す。</summary>
    private byte[] BrokenSevenZip()
    {
        var bytes = File.ReadAllBytes(GetSource("Password.7z"));
        return bytes[..(bytes.Length / 2)];
    }

    #endregion
}
