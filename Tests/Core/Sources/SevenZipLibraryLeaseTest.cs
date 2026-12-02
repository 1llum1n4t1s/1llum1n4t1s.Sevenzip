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
using NUnit.Framework;
using System;

namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// SevenZipLibrary.Lease (借用ハンドル) の参照カウント挙動をテストする。
/// </summary>
/// <remarks>
/// 旧実装は参照カウントが static で、借用側に返却済みフラグが無かったため
/// (1) Dispose のたびにカウントが減る (2) finalizer 経路で世代が差し替わった後の
/// 旧借用の返却が新世代のカウントを減らす、という 2 つの破綻があった。
/// </remarks>
[TestFixture]
class SevenZipLibraryLeaseTest
{
    /// <summary>
    /// 同じ Lease を 2 回 Dispose しても、借用中の別の Lease で作った COM オブジェクトは使える。
    /// </summary>
    /// <remarks>
    /// 二重 Dispose でカウントが余分に減ると、まだ借用中の別インスタンスの使用中に DLL がアンロードされる。
    /// 生きた COM オブジェクトだけが、空の書庫としてアイテム数 0 を返す。
    /// </remarks>
    [Test]
    public void Dispose_Twice_KeepsTheOtherLeaseUsable()
    {
        var lease1 = SevenZipLibrary.Acquire();
        using var lease2 = SevenZipLibrary.Acquire();

        lease1.Dispose();
        lease1.Dispose();

        Assert.That(CountItemsOfANewArchive(lease2), Is.EqualTo(0u));
    }

    /// <summary>返却済みの Lease で COM オブジェクトを作ろうとすると、ObjectDisposedException になる。</summary>
    [Test]
    public void GetInArchive_AfterDispose_ThrowsObjectDisposedException()
    {
        var lease = SevenZipLibrary.Acquire();
        lease.Dispose();

        Assert.That(() => lease.GetInArchive(Format.Zip), Throws.TypeOf<ObjectDisposedException>());
    }

    /// <summary>
    /// finalizer 経路の返却で世代が差し替わった後に、旧世代の Lease を Dispose しても、新世代の Lease は使える。
    /// </summary>
    /// <remarks>
    /// 旧実装ではカウントが static だったため、旧世代の返却が新世代のカウントを減らし、
    /// 使用中の新世代が共有インスタンスから外れて解放責任者を失っていた。
    /// </remarks>
    [Test]
    public void ReleaseFromFinalizer_ThenDisposingTheOldLeases_KeepsTheNextGenerationUsable()
    {
        var old1 = SevenZipLibrary.Acquire();
        var old2 = SevenZipLibrary.Acquire();
        old1.ReleaseFromFinalizer();
        old2.ReleaseFromFinalizer();
        using var new1 = SevenZipLibrary.Acquire();

        old1.Dispose();
        old2.Dispose();

        Assert.That(CountItemsOfANewArchive(new1), Is.EqualTo(0u));
    }

    /// <summary>Lease から Zip の COM オブジェクトを作り、開く前のアイテム数を返す。</summary>
    private static uint CountItemsOfANewArchive(SevenZipLibrary.Lease lease)
    {
        var archive = lease.GetInArchive(Format.Zip);
        var count = archive.GetNumberOfItems();
        lease.ReleaseComWrapper(archive);
        return count;
    }
}
