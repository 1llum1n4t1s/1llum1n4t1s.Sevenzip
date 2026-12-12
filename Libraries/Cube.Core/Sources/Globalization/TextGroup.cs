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
using System.Collections.Generic;
namespace Cube.Globalization;

/* ------------------------------------------------------------------------- */
///
/// TextGroup
///
/// <summary>
/// Represents a set of texts belonging to a specific language.
/// </summary>
///
/* ------------------------------------------------------------------------- */
[System.Obsolete("This type is not used by 1llum1n4t1s.Sevenzip and will be removed in a future major version.")]
public class TextGroup : Dictionary<string, string>
{
    /* --------------------------------------------------------------------- */
    ///
    /// TextGroup
    ///
    /// <summary>
    /// Initializes a new instance.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    public TextGroup() { }

    /* --------------------------------------------------------------------- */
    ///
    /// TextGroup
    ///
    /// <summary>
    /// Initializes a new instance with the specified arguments.
    /// </summary>
    ///
    /// <param name="src">Text collection.</param>
    ///
    /* --------------------------------------------------------------------- */
    public TextGroup(Dictionary<string, string> src) : base(src) { }
}
