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
using System;
namespace Cube.Collections;

///
/// NumericStringComparer
///
/// <summary>
/// Represents a string comparison operation that considers numeric
/// values.
/// </summary>
///
[System.Obsolete("This type is not used by 1llum1n4t1s.Sevenzip and will be removed in a future major version.")]
public class NumericStringComparer : StringComparer
{
    #region Constructors

    ///
    /// NumericStringComparer
    ///
    /// <summary>
    /// Initializes a new instance.
    /// </summary>
    ///
    public NumericStringComparer() : this(Ordinal) { }

    ///
    /// NumericStringComparer
    ///
    /// <summary>
    /// Initializes a new instance with the specified arguments.
    /// </summary>
    ///
    /// <param name="src">Raw string comparer.</param>
    ///
    public NumericStringComparer(StringComparer src) => _inner = src;

    #endregion

    #region Methods

    ///
    /// Compare
    ///
    /// <summary>
    /// Compares two string objects and returns an indication of their
    /// relative sort order.
    /// </summary>
    ///
    /// <param name="x">The first object to compare.</param>
    /// <param name="y">The second object to compare.</param>
    ///
    /// <returns>
    /// Zero if the specified objects are equal;
    /// Less than zero if x is less than y;
    /// otherwise, Greater than zero.
    /// </returns>
    ///
    public override int Compare(string x, string y)
    {
        if (x is null && y is null) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        return CompareSegments(x, y);
    }

    ///
    /// Equals
    ///
    /// <summary>
    /// Determines whether two string objects are equal.
    /// </summary>
    ///
    /// <param name="x">The first object to compare.</param>
    /// <param name="y">The second object to compare.</param>
    ///
    /// <returns>
    /// true if the specified objects are equal; otherwise, false.
    /// </returns>
    ///
    public override bool Equals(string x, string y) => _inner.Equals(x, y);

    ///
    /// GetHashCode
    ///
    /// <summary>
    /// Serves as a hash function for the specified object for hashing
    /// algorithms and data structures, such as a hash table.
    /// </summary>
    ///
    /// <param name="obj">
    /// The object for which to get a hash code.
    /// </param>
    ///
    /// <returns>Hash code for the specified object.</returns>
    ///
    public override int GetHashCode(string obj) => _inner.GetHashCode(obj);

    #endregion

    #region Implementations

    ///
    /// CompareSegments
    ///
    /// <summary>
    /// Compares two strings, treating consecutive digits as a number.
    /// </summary>
    ///
    private int CompareSegments(string x, string y)
    {
        var i = 0;
        var j = 0;

        while (i < x.Length && j < y.Length)
        {
            if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
            {
                var sx = GetNumericString(x, ref i);
                var sy = GetNumericString(y, ref j);

                if (long.TryParse(sx, out var nx) && long.TryParse(sy, out var ny))
                {
                    var z0 = nx.CompareTo(ny);
                    if (z0 != 0) return z0;
                }

                var z1 = _inner.Compare(sx, sy);
                if (z1 != 0) return z1;
            }
            else
            {
                var z = _inner.Compare(x[i++].ToString(), y[j++].ToString());
                if (z != 0) return z;
            }
        }

        return (i < x.Length).CompareTo(j < y.Length);
    }

    ///
    /// GetNumericString
    ///
    /// <summary>
    /// Gets the substring starting at the specified index that represents
    /// a numeric value, and advances the index past it.
    /// </summary>
    ///
    private static string GetNumericString(string src, ref int index)
    {
        var start = index;
        while (index < src.Length && char.IsNumber(src[index])) index++;
        return src[start..index];
    }

    #endregion

    #region Fields
    private readonly StringComparer _inner;
    #endregion
}
