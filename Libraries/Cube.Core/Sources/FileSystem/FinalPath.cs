using Microsoft.Win32.SafeHandles;
using System;
using System.IO;
using System.Runtime.InteropServices;
namespace Cube.FileSystem;

///
/// FinalPath
///
/// <summary>
/// Resolves the path that a junction, symbolic link, short name, substituted
/// drive, or extended-length notation actually points to.
/// </summary>
///
internal static partial class FinalPath
{
    #region Methods

    ///
    /// Resolve
    ///
    /// <summary>
    /// Gets the final path of the specified path.
    /// </summary>
    ///
    /// <param name="path">Path of an existing or missing item.</param>
    ///
    /// <returns>
    /// Final path of the nearest existing ancestor (including the path
    /// itself) followed by the remaining part, or null if it cannot be
    /// resolved.
    /// </returns>
    ///
    /// <remarks>
    /// ネットワーク共有の一部などは最終パスを返さない。その場合は呼び出し元が
    /// 文字列の比較だけで判定できるよう、例外にせず null を返す。
    /// </remarks>
    ///
    public static string Resolve(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

        for (var current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            using var handle = CreateFile(ToExtendedPath(current), 0, ShareAll, IntPtr.Zero,
                OpenExisting, FileFlagBackupSemantics, IntPtr.Zero);

            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastPInvokeError();
                if (error == ErrorFileNotFound || error == ErrorPathNotFound) continue;
                return null;
            }

            var dest = GetFinalPath(handle);
            if (dest is null) return null;

            var rest = full[current.Length..].TrimStart(Path.DirectorySeparatorChar);
            return Path.TrimEndingDirectorySeparator(rest.Length > 0 ? Path.Combine(dest, rest) : dest);
        }

        return null;
    }

    #endregion

    #region Implementations

    ///
    /// GetFinalPath
    ///
    /// <summary>
    /// Gets the normalized DOS path of the opened handle, or null.
    /// </summary>
    ///
    private static string GetFinalPath(SafeFileHandle handle)
    {
        var buffer = new char[short.MaxValue];
        var length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        return length > 0 && length < buffer.Length ? new(buffer, 0, (int)length) : null;
    }

    ///
    /// ToExtendedPath
    ///
    /// <summary>
    /// Adds the extended-length prefix to a long path.
    /// </summary>
    ///
    private static string ToExtendedPath(string src) =>
        src.Length < MaxPath || src.StartsWith(@"\\?\", StringComparison.Ordinal) ? src :
        src.StartsWith(@"\\", StringComparison.Ordinal) ? $@"\\?\UNC\{src[2..]}" :
        $@"\\?\{src}";

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    #endregion

    #region Fields
    private const uint ShareAll = 0x00000007;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const int MaxPath = 260;
    #endregion
}
