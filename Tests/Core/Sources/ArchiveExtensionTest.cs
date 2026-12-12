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

[TestFixture]
internal class ArchiveExtensionTest
{
    [TestCase(0u, 0)]
    [TestCase((uint)int.MaxValue, int.MaxValue)]
    public void ToSupportedItemCount_AcceptsIntRange(uint value, int expected) =>
        Assert.That(ArchiveExtension.ToSupportedItemCount(value), Is.EqualTo(expected));

    [Test]
    public void ToSupportedItemCount_RejectsLargerThanIntMax() =>
        Assert.That(() => ArchiveExtension.ToSupportedItemCount((uint)int.MaxValue + 1u),
            Throws.TypeOf<InvalidDataException>());

    /// <summary>
    /// VT_BOOL は 16 ビットの VARIANT_BOOL なので、上位ビットの値に左右されず下位 16 ビットだけで判定する。
    /// </summary>
    [TestCase(0x0000000000000000UL, false)]
    [TestCase(0xFFFFFFFFFFFF0000UL, false)]
    [TestCase(0x0000000000000001UL, true)]
    [TestCase(0x000000000000FFFFUL, true)]
    [TestCase(0xDEADBEEFCAFEFFFFUL, true)]
    public void PropVariant_Bool_UsesLowSixteenBits(ulong raw, bool expected)
    {
        var bytes = new byte[System.Runtime.CompilerServices.Unsafe.SizeOf<PropVariant>()];
        BitConverter.TryWriteBytes(bytes.AsSpan(0, 2), (ushort)System.Runtime.InteropServices.VarEnum.VT_BOOL);
        BitConverter.TryWriteBytes(bytes.AsSpan(8, 8), raw);

        var pv = System.Runtime.InteropServices.MemoryMarshal.Read<PropVariant>(bytes);

        Assert.That(pv.GetBool(), Is.EqualTo(expected));
        Assert.That(pv.Object, Is.EqualTo(expected));
    }
}
