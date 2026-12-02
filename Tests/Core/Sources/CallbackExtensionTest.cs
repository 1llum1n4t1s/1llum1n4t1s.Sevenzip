/* ------------------------------------------------------------------------- */
//
// Copyright (c) 2010 CubeSoft, Inc.
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//  http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
//
/* ------------------------------------------------------------------------- */
using NUnit.Framework;
using System;
using System.IO;
namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// CallbackExtension.ThrowIfError を、7z.dll を使わず直接呼んで検証するテスト。
/// 結果コードと Exceptions に積まれた例外の組から、呼び出し元へ投げる例外を決める。
/// </summary>
[TestFixture]
internal class CallbackExtensionTest
{
    #region Success

    /// <summary>成功コードで例外が積まれていなければ、何も投げない。</summary>
    [Test]
    public void SuccessWithoutExceptions_ThrowsNothing()
    {
        var callback = new CallbackProbe();

        Assert.That(() => callback.ThrowIfError((int)SevenZipCode.Success), Throws.Nothing);
    }

    /// <summary>成功コードでも、捕捉済みの I/O 例外があれば、それを内側に持つ UnknownError を投げる。</summary>
    [Test]
    public void SuccessWithAPushedException_ThrowsUnknownErrorWithTheInnerException()
    {
        var inner = new IOException("disk");
        var callback = new CallbackProbe();
        callback.Push(inner);

        var ex = Assert.Throws<SevenZipException>(() => callback.ThrowIfError((int)SevenZipCode.Success));

        Assert.That((ex.Code, ex.InnerException), Is.EqualTo((SevenZipCode.UnknownError, (Exception)inner)));
    }

    #endregion

    #region WrongPassword

    /// <summary>パスワードを確認する場合の WrongPassword は、EncryptionException を投げる。</summary>
    [Test]
    public void WrongPasswordWithPasswordCheck_ThrowsEncryptionException()
    {
        var callback = new CallbackProbe();

        Assert.Throws<EncryptionException>(
            () => callback.ThrowIfError((int)SevenZipCode.WrongPassword, checkPassword: true));
    }

    /// <summary>パスワードを確認しない場合の WrongPassword は、SevenZipException を投げる。</summary>
    [Test]
    public void WrongPasswordWithoutPasswordCheck_ThrowsSevenZipException()
    {
        var callback = new CallbackProbe();

        var ex = Assert.Throws<SevenZipException>(
            () => callback.ThrowIfError((int)SevenZipCode.WrongPassword));

        Assert.That((ex.Code, ex.InnerException), Is.EqualTo((SevenZipCode.WrongPassword, (Exception)null)));
    }

    #endregion

    #region Cancel

    /// <summary>例外が積まれていない Cancel は、利用者の中断として OperationCanceledException を投げる。</summary>
    [Test]
    public void CancelWithoutExceptions_ThrowsOperationCanceledException()
    {
        var callback = new CallbackProbe();

        var ex = Assert.Throws<OperationCanceledException>(
            () => callback.ThrowIfError((int)SevenZipCode.Cancel));

        Assert.That(ex.InnerException, Is.Null);
    }

    /// <summary>例外が積まれている Cancel は、失敗起因の中断として、その例外を内側に持つ Cancel を投げる。</summary>
    [Test]
    public void CancelWithAPushedException_ThrowsSevenZipExceptionWithTheInnerException()
    {
        var inner = new IOException("disk");
        var callback = new CallbackProbe();
        callback.Push(inner);

        var ex = Assert.Throws<SevenZipException>(() => callback.ThrowIfError((int)SevenZipCode.Cancel));

        Assert.That((ex.Code, ex.InnerException), Is.EqualTo((SevenZipCode.Cancel, (Exception)inner)));
    }

    #endregion

    #region Other codes

    /// <summary>その他のコードは、そのコードの SevenZipException を投げる。</summary>
    [Test]
    public void AnotherCode_ThrowsSevenZipExceptionWithTheCode()
    {
        var callback = new CallbackProbe();

        var ex = Assert.Throws<SevenZipException>(() => callback.ThrowIfError((int)SevenZipCode.DataError));

        Assert.That((ex.Code, ex.Message, ex.InnerException), Is.EqualTo((SevenZipCode.DataError, "DataError", (Exception)null)));
    }

    /// <summary>その他のコードで例外が積まれていれば、その例外を内側に持つ SevenZipException を投げる。</summary>
    [Test]
    public void AnotherCodeWithAPushedException_ThrowsSevenZipExceptionWithTheInnerException()
    {
        var inner = new IOException("disk");
        var callback = new CallbackProbe();
        callback.Push(inner);

        var ex = Assert.Throws<SevenZipException>(() => callback.ThrowIfError((int)SevenZipCode.DataError));

        Assert.That((ex.Code, ex.InnerException), Is.EqualTo((SevenZipCode.DataError, (Exception)inner)));
    }

    #endregion
}
