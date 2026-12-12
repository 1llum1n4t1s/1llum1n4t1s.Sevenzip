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
using Cube.FileSystem;
namespace Cube;

/* ------------------------------------------------------------------------- */
///
/// OpenDirectoryMessage
///
/// <summary>
/// Represents information to show the FolderBrowserDialog.
/// </summary>
///
/* ------------------------------------------------------------------------- */
[System.Obsolete("This type is not used by 1llum1n4t1s.Sevenzip and will be removed in a future major version.")]
public class OpenDirectoryMessage : CancelMessage<string>
{
    #region Constructors

    /* --------------------------------------------------------------------- */
    ///
    /// OpenDirectoryMessage
    ///
    /// <summary>
    /// Initializes a new instance of the OpenDirectoryMessage class.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    public OpenDirectoryMessage() : this(nameof(OpenDirectoryMessage)) { }

    /* --------------------------------------------------------------------- */
    ///
    /// OpenDirectoryMessage
    ///
    /// <summary>
    /// Initializes a new instance of the OpenDirectoryMessage class
    /// with the specified text.
    /// </summary>
    ///
    /// <param name="text">Message text.</param>
    ///
    /* --------------------------------------------------------------------- */
    public OpenDirectoryMessage(string text) : base(text) => Value = string.Empty;

    #endregion

    #region Properties

    /* --------------------------------------------------------------------- */
    ///
    /// NewButton
    ///
    /// <summary>
    /// Gets or sets a value indicating whether the New Folder button
    /// appears in the FolderBrowserDialog.
    /// </summary>
    ///
    /* --------------------------------------------------------------------- */
    public bool NewButton { get; set; } = true;

    #endregion

    #region Methods

    /* --------------------------------------------------------------------- */
    ///
    /// Set
    ///
    /// <summary>
    /// Sets a directory path to the Value property using the specified
    /// object.
    /// </summary>
    ///
    /// <param name="src">File or directory path information.</param>
    ///
    /* --------------------------------------------------------------------- */
    public void Set(Entity src) => Value =
        src is null     ? string.Empty :
        src.IsDirectory ? src.FullName :
                          src.DirectoryName;

    #endregion
}
