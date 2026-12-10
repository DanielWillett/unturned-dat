using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.Hashing;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
#if !(NETCOREAPP2_0_OR_GREATER || NETSTANDARD2_1_OR_GREATER)
using System.Text;
#endif

#pragma warning disable CS8500 // This takes the address of, gets the size of, or declares a pointer to a managed type

namespace UnturnedDat.Data.Utility;

/// <summary>
/// Case-sensitivity tools for file paths depending on the operating system.
/// </summary>
/// <remarks>Also contains poly-fills for functions not available in <c>.NET Standard 2.0</c>.</remarks>
public static class OSPathHelper
{
    public static bool IsCaseInsensitive { get; } = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ||
                                                    RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
#if NET7_0_OR_GREATER
    internal const UnixFileMode FileModeAllRw = UnixFileMode.UserRead | UnixFileMode.UserWrite
                                              | UnixFileMode.OtherRead | UnixFileMode.OtherWrite
                                              | UnixFileMode.GroupRead | UnixFileMode.GroupWrite;
#endif

#pragma warning disable CA1416
    internal const FileSystemRights FileRightsAllRw = FileSystemRights.Write
                                                      | FileSystemRights.Read
                                                      | FileSystemRights.Delete
                                                      | FileSystemRights.DeleteSubdirectoriesAndFiles
                                                      | FileSystemRights.Synchronize;
#pragma warning restore

    public static StringComparer PathComparer => IsCaseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    public static StringComparison PathComparison => IsCaseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// Checks whether a path has the given extension.
    /// </summary>
    /// <param name="path">The original file path.</param>
    /// <param name="ext">The extension. Works whether or not the period is included.</param>
    public static bool IsExtension(ReadOnlySpan<char> path, string ext)
    {
        if (ext.Length == 0)
            return false;

        ReadOnlySpan<char> extension = GetExtension(path);

        if (ext[0] == '.')
        {
            return extension.Equals(ext, PathComparison);
        }
        
        if (extension.Length == 0)
        {
            return false;
        }

        return extension.Slice(1).Equals(ext, PathComparison);
    }

    /// <summary>
    /// Checks whether a path has the given file name.
    /// </summary>
    /// <param name="path">The original file path.</param>
    /// <param name="fileName">The file name.</param>
    public static bool IsFileName(string path, string fileName)
    {
        if (fileName.Length == 0)
            return false;

        int offset = path.Length;
        int start = offset - fileName.Length;
        if (start < 0)
            return false;

        ReadOnlySpan<char> correspondingSection = path.AsSpan(start);
        if (!correspondingSection.Equals(fileName, PathComparison))
        {
            return false;
        }

        if (start == 0)
            return true;

        char prevChar = path[start - 1];
        return prevChar == Path.DirectorySeparatorChar || prevChar == Path.AltDirectorySeparatorChar;
    }

    /// <inheritdoc cref="Contains(string,string,StringComparison)"/>
    public static bool Contains(string directory, string path)
    {
        return Contains(directory, path, PathComparison);
    }

    /// <summary>
    /// Checks whether a <paramref name="path"/> is within the given <paramref name="directory"/>.
    /// Expects that both paths are absolute and normalized.
    /// </summary>
    /// <remarks>Effectively the same as <c><paramref name="path"/>.StartsWith(<paramref name="directory"/>, <see cref="PathComparison"/>)</c> but handles the following edge case:
    /// <code>"Folder1/Folder23".StartsWith("Folder1/Folder2")</code>
    /// </remarks>
    public static bool Contains(string directory, string path, StringComparison comparison)
    {
        if (directory.Length == 0 || directory.Length > path.Length)
            return false;

        char lastChar = directory[^1];
        // trim trailing slash
        if (lastChar == Path.DirectorySeparatorChar || lastChar == Path.AltDirectorySeparatorChar)
            return Contains(directory.AsSpan(0, directory.Length - 1), path, comparison);

        if (!path.StartsWith(directory, comparison))
            return false;

        if (path.Length == directory.Length)
            return true;

        lastChar = path[directory.Length];
        return lastChar == Path.DirectorySeparatorChar || lastChar == Path.AltDirectorySeparatorChar;
    }

    /// <inheritdoc cref="Contains(string,string,StringComparison)"/>
    public static bool Contains(ReadOnlySpan<char> directory, ReadOnlySpan<char> path)
    {
        return Contains(directory, path, PathComparison);
    }

    /// <inheritdoc cref="Contains(string,string,StringComparison)"/>
    public static bool Contains(ReadOnlySpan<char> directory, ReadOnlySpan<char> path, StringComparison comparison)
    {
        if (directory.Length == 0 || directory.Length > path.Length)
            return false;

        // trim trailing slash
        char lastChar = directory[^1];
        if (lastChar == Path.DirectorySeparatorChar || lastChar == Path.AltDirectorySeparatorChar)
        {
            directory = directory[..^1];
        }

        if (!path.StartsWith(directory, comparison))
            return false;

        if (path.Length == directory.Length)
            return true;

        lastChar = path[directory.Length];
        return lastChar == Path.DirectorySeparatorChar || lastChar == Path.AltDirectorySeparatorChar;
    }

    /// <summary>
    /// Checks whether two paths are exactly equal. Ignores case on OS's that ignore case in paths.
    /// </summary>
    public static bool PathsEqual(ReadOnlySpan<char> path1, ReadOnlySpan<char> path2)
    {
        int l = path1.Length;
        if (l != path2.Length)
            return false;

        bool allEqual = true;
        if (IsCaseInsensitive)
        {
            for (int i = l - 1; i >= 0; --i)
            {
                if (char.ToUpperInvariant(path1[i]) == char.ToUpperInvariant(path2[i]))
                    continue;

                allEqual = false;
                break;
            }
        }
        else
        {
            for (int i = l - 1; i >= 0; --i)
            {
                if (path1[i] == path2[i])
                    continue;

                allEqual = false;
                break;
            }
        }

        return allEqual;
    }

    /// <summary>
    /// Replaces all instances of <see cref="Path.DirectorySeparatorChar"/> with '<c>/</c>'.
    /// </summary>
    /// <remarks>No-op if <see cref="Path.DirectorySeparatorChar"/> is already '<c>/</c>'.</remarks>
    public static string ReplaceWithUnixSeparators(string path)
    {
        if (Path.DirectorySeparatorChar == '/')
            return path;

#if !NETCOREAPP2_1_OR_GREATER && !NETSTANDARD2_1_OR_GREATER
        // see span implementation
        if (path.Length > 256)
            return path.Replace(Path.DirectorySeparatorChar, '/');
#endif

        return ReplaceWithUnixSeparators(path.AsSpan());
    }

    /// <inheritdoc cref="ReplaceWithUnixSeparators(string)"/>
    public static string ReplaceWithUnixSeparators(ReadOnlySpan<char> path)
    {
        if (Path.DirectorySeparatorChar == '/')
            return path.ToString();
#if NET9_0_OR_GREATER
        return string.Create(path.Length, path, static (span, state) =>
        {
            ReplaceToSpan(state, span, Path.DirectorySeparatorChar, '/');
        });
#elif NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
        unsafe
        {
            UnixPathState state;
            state.Span = &path;
            return string.Create(path.Length, state, static (span, state) =>
            {
                ReplaceToSpan(*state.Span, span, Path.DirectorySeparatorChar, '/');
            });
        }
#else
        if (path.Length > 256)
        {
            // avoid stack overflow (results in a ~512B maximum stackalloc)
            return path.ToString().Replace(Path.DirectorySeparatorChar, '/');
        }

        Span<char> buffer = stackalloc char[path.Length];
        ReplaceToSpan(path, buffer, Path.DirectorySeparatorChar, '/');
        return buffer.ToString();
#endif
    }

    private static void ReplaceToSpan(ReadOnlySpan<char> src, Span<char> dst, char from, char to)
    {
        src.CopyTo(dst);
        int index = -1;
        while (index + 1 < src.Length)
        {
            int startIndex = index + 1;
            int newIndex = src.Slice(startIndex).IndexOf(from);
            if (newIndex < 0)
                break;
            newIndex += startIndex;
            dst[newIndex] = to;
            index = newIndex;
        }
    }

#if !NET9_0_OR_GREATER && (NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER)
    private unsafe struct UnixPathState
    {
        public ReadOnlySpan<char>* Span;
    }
#endif

    /// <summary>
    /// Removes the trailing extension and period.
    /// <para>
    /// Example: <c>"Folder\File.txt"</c> -> <c>"Folder\File"</c>.
    /// </para>
    /// <remarks>Only works with strings that use the current platform's path separator.</remarks>
    /// </summary>
    public static ReadOnlySpan<char> RemoveExtension(ReadOnlySpan<char> path)
    {
        int extIndex = path.LastIndexOf('.');
        int fileNameIndex = path.LastIndexOf(Path.DirectorySeparatorChar);
        if (extIndex >= 0 && extIndex > fileNameIndex)
        {
            path = path.Slice(0, extIndex);
        }

        return path;
    }

    /// <summary>
    /// Gets the extension of a file, including the period.
    /// </summary>
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
#endif
    public static ReadOnlySpan<char> GetExtension(ReadOnlySpan<char> path)
    {
#if NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
        return Path.GetExtension(path);
#else
        int extIndex = path.LastIndexOf('.');
        int fileNameIndex = path.LastIndexOf(Path.DirectorySeparatorChar);
        if (Path.AltDirectorySeparatorChar != Path.DirectorySeparatorChar)
        {
            int altIndex = path.LastIndexOf(Path.AltDirectorySeparatorChar);
            fileNameIndex = Math.Max(fileNameIndex, altIndex);
        }

        if (extIndex >= 0 && extIndex > fileNameIndex)
        {
            return path.Slice(extIndex);
        }

        return ReadOnlySpan<char>.Empty;
#endif
    }

    /// <summary>
    /// Gets the name of a file or directory.
    /// </summary>
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
#endif
    public static ReadOnlySpan<char> GetFileName(ReadOnlySpan<char> path)
    {
#if NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
        return Path.GetFileName(path);
#else
        int fileNameIndex = path.LastIndexOf(Path.DirectorySeparatorChar);
        if (Path.AltDirectorySeparatorChar != Path.DirectorySeparatorChar)
        {
            int altIndex = path.LastIndexOf(Path.AltDirectorySeparatorChar);
            fileNameIndex = Math.Max(fileNameIndex, altIndex);
        }

        return fileNameIndex >= 0 && fileNameIndex + 1 < path.Length ? path.Slice(fileNameIndex + 1) : ReadOnlySpan<char>.Empty;
#endif
    }

    /// <summary>
    /// Gets the name of a directory or file without it's extension.
    /// </summary>
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
#endif
    public static ReadOnlySpan<char> GetFileNameWithoutExtension(ReadOnlySpan<char> path)
    {
#if NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
        return Path.GetFileNameWithoutExtension(path);
#else
        ReadOnlySpan<char> fileName = GetFileName(path);
        int extStart = fileName.LastIndexOf('.');
        return extStart >= 0 ? fileName[..extStart] : fileName;
#endif
    }

    /// <summary>
    /// Removes the trailing directory separator from a directory path, as well as trims the path.
    /// </summary>
    /// <remarks>Null or empty values are left as-is.</remarks>
    public static void TrimTrailingSlash([NotNullIfNotNull(nameof(path))] ref string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;

        path = path.Trim();
        int ind = path.Length - 1;
        while (ind >= 0 && (path[ind] == Path.DirectorySeparatorChar || path[ind] == Path.AltDirectorySeparatorChar))
            --ind;

        if (ind < path.Length - 1)
            path = path.Substring(0, ind + 1);
    }

    /// <summary>
    /// Removes the trailing directory separator from a directory path, as well as trims the path.
    /// </summary>
    /// <remarks>Empty values are left as-is.</remarks>
    public static void TrimTrailingSlash(ref ReadOnlySpan<char> path)
    {
        path = path.Trim();
        while (!path.IsEmpty && (path[^1] == Path.DirectorySeparatorChar || path[^1] == Path.AltDirectorySeparatorChar))
            path = path[..^1];
    }

    /// <summary>
    /// Normalizes a directory path by trimming, removing '..' sections, and removing any trailing slashes.
    /// </summary>
    /// <remarks>The <paramref name="path"/> will be assigned <see langword="null"/> if its invalid.</remarks>
    public static void NormalizeDirectoryPath(ref string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;

        TrimTrailingSlash(ref path);
        try
        {
            path = Path.GetFullPath(path);
        }
        catch (ArgumentException) { path = null; }
        catch (PathTooLongException) { path = null; }
        catch (NotSupportedException) { path = null; }
    }

    /// <summary>
    /// Normalizes a file path by trimming, removing '..' sections.
    /// </summary>
    /// <remarks>The <paramref name="path"/> will be assigned <see langword="null"/> if its invalid.</remarks>
    public static void NormalizeFilePath(ref string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;

        try
        {
            path = Path.GetFullPath(path);
        }
        catch (ArgumentException) { path = null; }
        catch (PathTooLongException) { path = null; }
        catch (NotSupportedException) { path = null; }
    }

    /// <summary>
    /// Creates a directory with read/write permission for all users on Unix only. On Windows the directory will be created like normal.
    /// </summary>
    /// <remarks>Permissions won't be updated for existing directories.</remarks>
    public static void CreateReadWriteDirectoryForAllUsersOnUnix(string directory)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            CreateReadWriteDirectoryForAllUsers(directory);
        }
    }

    /// <summary>
    /// Creates a directory with read/write permission for all users.
    /// </summary>
    /// <remarks>Permissions won't be updated for existing directories.</remarks>
    public static void CreateReadWriteDirectoryForAllUsers(string directory)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            DirectoryInfo dir = new DirectoryInfo(directory);
            if (dir.Exists)
                return;
            
            dir.Create();

            try
            {
                DirectorySecurity accessCtrl = dir.GetAccessControl();
                accessCtrl.AddAccessRule(
                    new FileSystemAccessRule(
                        "Everyone",
                        FileRightsAllRw,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                        PropagationFlags.None,
                        AccessControlType.Allow
                    )
                );
                dir.SetAccessControl(accessCtrl);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        }
        else
        {
#if NET7_0_OR_GREATER
            Directory.CreateDirectory(directory, FileModeAllRw);
#else
            Directory.CreateDirectory(directory);
#endif
        }
    }

    /// <summary>
    /// Removes the trailing file/directory name.
    /// <para>
    /// Examples:<br/>
    /// <c>"Folder\File.txt"</c> -> <c>"Folder"</c><br/>
    /// <c>"File.txt"</c> -> <c>""</c><br/>
    /// <c>"./File.txt"</c> -> <c>""</c>
    /// </para>
    /// <remarks>Only works with strings that use the current platform's path separator.</remarks>
    /// </summary>
    /// <returns>The original path with the file name removed. An empty span if the file path doesn't have a directory.</returns>
    public static ReadOnlySpan<char> GetDirectoryName(ReadOnlySpan<char> path)
    {
        int fileNameIndex = path.LastIndexOf(Path.DirectorySeparatorChar);
        if (fileNameIndex >= 0)
        {
            path = path.Slice(0, fileNameIndex);
            if (path.Length == 1 && path[0] == '.')
            {
                return ReadOnlySpan<char>.Empty;
            }
        }
        else
        {
            path = ReadOnlySpan<char>.Empty;
        }

        return path;
    }

    /// <summary>
    /// Gets the full path of <paramref name="path"/> when interpreted relative to <paramref name="basePath"/>.
    /// </summary>
    public static string GetFullPath(string path, string basePath)
    {
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
        return Path.GetFullPath(path, basePath);
#else
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (basePath == null) throw new ArgumentNullException(nameof(basePath));

        if (!IsPathFullyQualified(basePath))
            throw new ArgumentException("Base path is not fully qualified", nameof(basePath));

        if (path.IndexOf('\0') >= 0)
            throw new ArgumentException("Path contains null character.", nameof(path));
        if (basePath.IndexOf('\0') >= 0)
            throw new ArgumentException("Path contains null character.", nameof(basePath));

        if (IsPathFullyQualified(path))
            return Path.GetFullPath(path);

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return Path.GetFullPath(Path.Combine(basePath, path));
        }

        int length = path.Length;
        string combinedPath;
        if (length >= 1 && (path[0] == Path.DirectorySeparatorChar || path[0] == Path.AltDirectorySeparatorChar))
        {
            // Path is current drive rooted i.e. starts with \:
            // "\Foo" and "C:\Bar" => "C:\Foo"
            // "\Foo" and "\\?\C:\Bar" => "\\?\C:\Foo"
            combinedPath = Combine(Path.GetPathRoot(basePath), path.AsSpan(1)); // Cut the separator to ensure we don't end up with two separators when joining with the root.
        }
        else if (length >= 2 && WindowsIsValidDriveChar(path[0]) && path[1] == Path.VolumeSeparatorChar)
        {
            // Drive relative paths
            if (WindowsGetVolumeName(path).Equals(WindowsGetVolumeName(basePath), StringComparison.OrdinalIgnoreCase))
            {
                // Matching root
                // "C:Foo" and "C:\Bar" => "C:\Bar\Foo"
                // "C:Foo" and "\\?\C:\Bar" => "\\?\C:\Bar\Foo"
                combinedPath = Combine(basePath, path.AsSpan(2));
            }
            else
            {
                // No matching root, root to specified drive
                // "D:Foo" and "C:\Bar" => "D:Foo"
                // "D:Foo" and "\\?\C:\Bar" => "\\?\D:\Foo"
                combinedPath = !WindowsIsDevice(basePath.AsSpan())
                    ? path.Insert(2, @"\")
                    : length == 2
                        ? Combine(basePath.AsSpan(0, 4), path.AsSpan(), @"\".AsSpan())
                        : Combine(basePath.AsSpan(0, 4), path.AsSpan(0, 2), @"\".AsSpan(), path.AsSpan(2));
            }
        }
        else
        {
            // "Simple" relative path
            // "Foo" and "C:\Bar" => "C:\Bar\Foo"
            // "Foo" and "\\?\C:\Bar" => "\\?\C:\Bar\Foo"
            combinedPath = Path.Combine(basePath, path);
        }

        // Device paths are normalized by definition, so passing something of this format (i.e. \\?\C:\.\tmp, \\.\C:\foo)
        // to Windows APIs won't do anything by design. Additionally, GetFullPathName() in Windows doesn't root
        // them properly. As such we need to manually remove segments and not use GetFullPath().

        return WindowsIsDevice(combinedPath.AsSpan())
            ? RemoveRelativeSegments(combinedPath, Path.GetPathRoot(combinedPath).Length)
            : Path.GetFullPath(combinedPath);
#endif
    }

#if !(NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER)
    private static bool IsPathFullyQualified(string path)
    {
        // adapted from .NET source

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return Path.IsPathRooted(path);
        }

        if (path.Length < 2)
        {
            // It isn't fixed, it must be relative.  There is no way to specify a fixed
            // path with one character (or less).
            return true;
        }

        if (path[0] == Path.DirectorySeparatorChar || path[0] == Path.AltDirectorySeparatorChar)
        {
            // There is no valid way to specify a relative path with two initial slashes or
            // \? as ? isn't valid for drive relative paths and \??\ is equivalent to \\?\
            return !(path[1] == '?' || path[1] == Path.DirectorySeparatorChar || path[1] == Path.AltDirectorySeparatorChar);
        }

        // The only way to specify a fixed path that doesn't begin with two slashes
        // is the drive, colon, slash format- i.e. C:\
        return !((path.Length >= 3)
                 && (path[1] == Path.VolumeSeparatorChar)
                 && (path[2] == Path.DirectorySeparatorChar || path[2] == Path.AltDirectorySeparatorChar)
                 // To match old behavior we'll check the drive character for validity as the path is technically
                 // not qualified if you don't have a valid drive. "=:\" is the "=" file's default data stream.
                 && WindowsIsValidDriveChar(path[0]));
    }

    private static bool WindowsIsValidDriveChar(char value)
    {
        // adapted from .NET source
        return (uint)((value | 0x20) - 'a') <= 'z' - 'a';
    }

    private static ReadOnlySpan<char> WindowsGetVolumeName(string path)
    {
        // adapted from .NET source

        // 3 cases: UNC ("\\server\share"), Device ("\\?\C:\"), or Dos ("C:\")
        ReadOnlySpan<char> root = Path.GetPathRoot(path);
        if (root.Length == 0)
            return root;

        // Cut from "\\?\UNC\Server\Share" to "Server\Share"
        // Cut from  "\\Server\Share" to "Server\Share"
        int startOffset = WindowsGetUncRootLength(path);
        if (startOffset == -1)
        {
            if (WindowsIsDevice(path))
            {
                startOffset = 4; // Cut from "\\?\C:\" to "C:"
            }
            else
            {
                startOffset = 0; // e.g. "C:"
            }
        }

        ReadOnlySpan<char> pathToTrim = root.Slice(startOffset);
        if (!pathToTrim.IsEmpty && (pathToTrim[^1] == Path.DirectorySeparatorChar || pathToTrim[^1] == Path.AltDirectorySeparatorChar))
            pathToTrim = pathToTrim[..^1];
        return pathToTrim;
    }

    private static int WindowsGetUncRootLength(ReadOnlySpan<char> path)
    {
        // adapted from .NET source

        bool isDevice = WindowsIsDevice(path);

        if (!isDevice && path.Slice(0, 2).Equals(@"\\".AsSpan(), StringComparison.Ordinal))
            return 2;
        else if (isDevice && path.Length >= 8
                          && (path.Slice(0, 8).Equals(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)
                              || path.Slice(5, 4).Equals(@"UNC\".AsSpan(), StringComparison.OrdinalIgnoreCase)))
            return 8;

        return -1;
    }

    private static bool WindowsIsDevice(ReadOnlySpan<char> path)
    {
        // adapted from .NET source

        // If the path begins with any two separators is will be recognized and normalized and prepped with
        // "\??\" for internal usage correctly. "\??\" is recognized and handled, "/??/" is not.
        return WindowsIsExtended(path)
               ||
               (
                   path.Length >= 4
                   && (path[0] == Path.DirectorySeparatorChar || path[0] == Path.AltDirectorySeparatorChar)
                   && (path[1] == Path.DirectorySeparatorChar || path[1] == Path.AltDirectorySeparatorChar)
                   && (path[2] == '.' || path[2] == '?')
                   && (path[3] == Path.DirectorySeparatorChar || path[3] == Path.AltDirectorySeparatorChar)
               );
    }

    private static bool WindowsIsExtended(ReadOnlySpan<char> path)
    {
        // adapted from .NET source

        // While paths like "//?/C:/" will work, they're treated the same as "\\.\" paths.
        // Skipping of normalization will *only* occur if back slashes ('\') are used.
        return path.Length >= 4
               && path[0] == '\\'
               && (path[1] == '\\' || path[1] == '?')
               && path[2] == '?'
               && path[3] == '\\';
    }

    internal static string RemoveRelativeSegments(string path, int rootLength)
    {
        // adapted from .NET source

        Span<char> bufferSize = stackalloc char[path.Length];

        int index = 0;
        if (RemoveRelativeSegments(path, rootLength, bufferSize, ref index))
        {
            path = bufferSize.Slice(0, index).ToString();
        }

        return path;
    }

    internal static bool RemoveRelativeSegments(ReadOnlySpan<char> path, int rootLength, Span<char> outSpan, ref int index)
    {
        // adapted from .NET source

        bool flippedSeparator = false;

        int skip = rootLength;
        // We treat "\.." , "\." and "\\" as a relative segment. We want to collapse the first separator past the root presuming
        // the root actually ends in a separator. Otherwise the first segment for RemoveRelativeSegments
        // in cases like "\\?\C:\.\" and "\\?\C:\..\", the first segment after the root will be ".\" and "..\" which is not considered as a relative segment and hence not be removed.
        if (path[skip - 1] == Path.DirectorySeparatorChar || path[skip - 1] == Path.AltDirectorySeparatorChar)
            skip--;

        // Remove "//", "/./", and "/../" from the path by copying each character to the output,
        // except the ones we're removing, such that the builder contains the normalized path
        // at the end.
        if (skip > 0)
        {
            path.Slice(0, skip).CopyTo(outSpan.Slice(index));
            index += skip;
        }

        for (int i = skip; i < path.Length; i++)
        {
            char c = path[i];

            if ((c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar) && i + 1 < path.Length)
            {
                // Skip this character if it's a directory separator and if the next character is, too,
                // e.g. "parent//child" => "parent/child"
                if (path[i + 1] == Path.DirectorySeparatorChar || path[i + 1] == Path.AltDirectorySeparatorChar)
                {
                    continue;
                }

                // Skip this character and the next if it's referring to the current directory,
                // e.g. "parent/./child" => "parent/child"
                if ((i + 2 == path.Length || (path[i + 2] == Path.DirectorySeparatorChar || path[i + 2] == Path.AltDirectorySeparatorChar)) &&
                    path[i + 1] == '.')
                {
                    i++;
                    continue;
                }

                // Skip this character and the next two if it's referring to the parent directory,
                // e.g. "parent/child/../grandchild" => "parent/grandchild"
                if (i + 2 < path.Length &&
                    (i + 3 == path.Length || (path[i + 3] == Path.DirectorySeparatorChar || path[i + 3] == Path.AltDirectorySeparatorChar)) &&
                    path[i + 1] == '.' && path[i + 2] == '.')
                {
                    // Unwind back to the last slash (and if there isn't one, clear out everything).
                    int s;
                    for (s = index - 1; s >= skip; s--)
                    {
                        if (outSpan[s] == Path.DirectorySeparatorChar || outSpan[s] == Path.AltDirectorySeparatorChar)
                        {
                            index = (i + 3 >= path.Length && s == skip) ? s + 1 : s; // to avoid removing the complete "\tmp\" segment in cases like \\?\C:\tmp\..\, C:\tmp\..
                            break;
                        }
                    }
                    if (s < skip)
                    {
                        index = skip;
                    }

                    i += 2;
                    continue;
                }
            }

            // Normalize the directory separator if needed
            if (c != Path.DirectorySeparatorChar && c == Path.AltDirectorySeparatorChar)
            {
                c = Path.DirectorySeparatorChar;
                flippedSeparator = true;
            }

            outSpan[index] = c;
            ++index;
        }

        // If we haven't changed the source path, return the original
        if (!flippedSeparator && index == path.Length)
        {
            return false;
        }

        // We may have eaten the trailing separator from the root when we started and not replaced it
        if (skip != rootLength && index < rootLength)
        {
            outSpan[index] = path[rootLength - 1];
            ++index;
        }

        return true;
    }
#endif

    /// <summary>
    /// Gets a the path of <paramref name="path"/> relative to <paramref name="relativeTo"/>.
    /// </summary>
    public static string GetRelativePath(string relativeTo, string path)
    {
#if NETCOREAPP2_0_OR_GREATER || NETSTANDARD2_1_OR_GREATER
        return Path.GetRelativePath(relativeTo, path);
#else
        // adapted from .NET source
        // https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/runtime/src/libraries/System.Private.CoreLib/src/System/IO/Path.cs#L856C13-L856C85

        ReadOnlySpan<char> relativeToSpan = relativeTo.AsSpan();
        ReadOnlySpan<char> pathSpan = path.AsSpan();
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            relativeToSpan = relativeToSpan.Trim();
            pathSpan = pathSpan.Trim();
        }

        if (relativeToSpan.IsEmpty)
            throw new ArgumentException("Path is empty.", nameof(relativeTo));
        if (pathSpan.IsEmpty)
            throw new ArgumentException("Path is empty.", nameof(path));

        relativeTo = Path.GetFullPath(relativeTo);
        path = Path.GetFullPath(path);

        if (!string.Equals(Path.GetPathRoot(relativeTo), path, PathComparison))
            return path;

        int commonLength = GetCommonPathLength(relativeTo, path);

        // If there is nothing in common they can't share the same root, return the "to" path as is.
        if (commonLength == 0)
            return path;

        // Trailing separators aren't significant for comparison
        int relativeToLength = relativeTo.Length;
        if (relativeTo.Length > 0 && (relativeTo[^1] == Path.DirectorySeparatorChar || relativeTo[^1] == Path.AltDirectorySeparatorChar))
            relativeToLength--;

        bool pathEndsInSeparator = path.Length > 0 && (path[^1] == Path.DirectorySeparatorChar || path[^1] == Path.AltDirectorySeparatorChar);
        int pathLength = path.Length;
        if (pathEndsInSeparator)
            pathLength--;

        // If we have effectively the same path, return "."
        if (relativeToLength == pathLength && commonLength >= relativeToLength) return ".";

        // We have the same root, we need to calculate the difference now using the
        // common Length and Segment count past the length.
        //
        // Some examples:
        //
        //  C:\Foo C:\Bar L3, S1 -> ..\Bar
        //  C:\Foo C:\Foo\Bar L6, S0 -> Bar
        //  C:\Foo\Bar C:\Bar\Bar L3, S2 -> ..\..\Bar\Bar
        //  C:\Foo\Foo C:\Foo\Bar L7, S1 -> ..\Bar

        StringBuilder sb = new StringBuilder();
        sb.EnsureCapacity(Math.Max(relativeTo.Length, path.Length));

        // Add parent segments for segments past the common on the "from" path
        if (commonLength < relativeToLength)
        {
            sb.Append("..");

            for (int i = commonLength + 1; i < relativeToLength; i++)
            {
                if (relativeTo[i] == Path.DirectorySeparatorChar || relativeTo[i] == Path.AltDirectorySeparatorChar)
                {
                    sb.Append(Path.DirectorySeparatorChar);
                    sb.Append("..");
                }
            }
        }
        else if (path[commonLength] == Path.DirectorySeparatorChar || path[commonLength] == Path.AltDirectorySeparatorChar)
        {
            // No parent segments and we need to eat the initial separator
            //  (C:\Foo C:\Foo\Bar case)
            commonLength++;
        }

        // Now add the rest of the "to" path, adding back the trailing separator
        int differenceLength = pathLength - commonLength;
        if (pathEndsInSeparator)
            differenceLength++;

        if (differenceLength > 0)
        {
            if (sb.Length > 0)
            {
                sb.Append(Path.DirectorySeparatorChar);
            }

            sb.Append(path, commonLength, differenceLength);
        }

        return sb.ToString();
#endif
    }

#if !(NETCOREAPP2_0_OR_GREATER || NETSTANDARD2_1_OR_GREATER)
    private static int GetCommonPathLength(string first, string second)
    {
        // adapted from .NET source
        int commonChars;

        if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second))
        {
            commonChars = 0;
        }
        else
        {
            if (IsCaseInsensitive)
            {
                for (commonChars = 0; (uint)commonChars < (uint)first.Length; commonChars++)
                {
                    if (commonChars >= second.Length || char.ToUpperInvariant(first[commonChars]) != char.ToUpperInvariant(second[commonChars]))
                    {
                        break;
                    }
                }
            }
            else
            {
                for (commonChars = 0; (uint)commonChars < (uint)first.Length; commonChars++)
                {
                    if (commonChars >= second.Length || first[commonChars] != second[commonChars])
                    {
                        break;
                    }
                }
            }
        }

        if (commonChars == 0)
            return commonChars;

        if (commonChars == first.Length
            && (commonChars == second.Length || second[commonChars] == Path.DirectorySeparatorChar || second[commonChars] == Path.AltDirectorySeparatorChar))
            return commonChars;

        if (commonChars == second.Length && (first[commonChars] == Path.DirectorySeparatorChar || first[commonChars] == Path.AltDirectorySeparatorChar))
            return commonChars;

        while (commonChars > 0 && !(first[commonChars - 1] == Path.DirectorySeparatorChar || first[commonChars - 1] == Path.AltDirectorySeparatorChar))
            commonChars--;

        return commonChars;
    }
#endif

    /// <summary>
    /// Combines a root folder with the given path, converting Unix directory separators to the current platform's directory separator.
    /// </summary>
    /// <param name="baseFolder">The base folder which should already be using the correct separators.</param>
    /// <param name="path">The relative path that may not be using the correct separators.</param>
    /// <returns>The two paths combined.</returns>
    public static string CombineWithBaseFolderAndFixDirectorySeparators(ReadOnlySpan<char> baseFolder, ReadOnlySpan<char> path)
    {
        TrimSeparatorsFromCombiningPaths(ref baseFolder, ref path);

        int length = baseFolder.Length + 1 + path.Length;
#if NET9_0_OR_GREATER
        CombinePathState state;
        state.Base = baseFolder;
        state.Span = path;
        return string.Create(length, state, static (span, state) =>
        {
            Core(span, state.Base, state.Span);
        });
#elif NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
        unsafe
        {
            CombinePathState state;
            state.Base = &baseFolder;
            state.Span = &path;
            return string.Create(length, state, static (span, state) =>
            {
                Core(span, *state.Base, *state.Span);
            });
        }
#else
        if (length > 256)
        {
            return Path.GetFullPath(Path.Combine(baseFolder.ToString(), path.ToString()));
        }

        Span<char> buffer = stackalloc char[length];
        Core(buffer, baseFolder, path);
        return buffer.ToString();
#endif

        static void Core(Span<char> buffer, ReadOnlySpan<char> baseFolder, ReadOnlySpan<char> path)
        {
            baseFolder.CopyTo(buffer);
            int index = baseFolder.Length;
            buffer[index] = Path.DirectorySeparatorChar;
            ++index;
            if (Path.DirectorySeparatorChar != '/')
            {
                ReplaceToSpan(path, buffer[index..], '/', Path.DirectorySeparatorChar);
            }
            else
            {
                path.CopyTo(buffer[index..]);
            }
        }
    }

    private static void TrimSeparatorsFromCombiningPaths(ref ReadOnlySpan<char> baseFolder, ref ReadOnlySpan<char> path)
    {
        if (!baseFolder.IsEmpty)
        {
            char last = baseFolder[^1];
            if (last == Path.DirectorySeparatorChar || last == Path.AltDirectorySeparatorChar)
            {
                baseFolder = baseFolder[..^1];
            }
        }

        if (!path.IsEmpty)
        {
            char first = path[0];
            if (first == Path.DirectorySeparatorChar || first == Path.AltDirectorySeparatorChar)
            {
                path = path[1..];
            }
        }
    }

#if !NETCOREAPP3_0_OR_GREATER
    private static void TrimSeparatorsFromPathEnds(ref ReadOnlySpan<char> path)
    {
        if (path.IsEmpty)
            return;

        char last = path[^1];
        if (last == Path.DirectorySeparatorChar || last == Path.AltDirectorySeparatorChar)
        {
            path = path[..^1];
            if (path.IsEmpty)
                return;
        }

        char first = path[0];
        if (first == Path.DirectorySeparatorChar || first == Path.AltDirectorySeparatorChar)
        {
            path = path[1..];
        }
    }
#endif

#if NET9_0_OR_GREATER
    private ref struct CombinePathState
    {
        public ReadOnlySpan<char> Base;
        public ReadOnlySpan<char> Span;
    }
#elif NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
    private unsafe struct CombinePathState
    {
        public ReadOnlySpan<char>* Base;
        public ReadOnlySpan<char>* Span;
    }
#endif

    /// <summary>
    /// Combines two path segments.
    /// </summary>
    /// <param name="baseFolder">The first part of the path. Can be empty.</param>
    /// <param name="path">The second part of the path.</param>>
    public static string Combine(ReadOnlySpan<char> baseFolder, ReadOnlySpan<char> path)
    {
#if NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
        return Path.Join(baseFolder, path);
#else
        if (baseFolder.Length == 0)
            return path.ToString();
        if (path.Length == 0)
            return baseFolder.ToString();

        TrimSeparatorsFromCombiningPaths(ref baseFolder, ref path);

        int length = baseFolder.Length + 1 + path.Length;
        if (length > 260)
        {
            return Path.GetFullPath(Path.Combine(baseFolder.ToString(), path.ToString()));
        }

        Span<char> buffer = stackalloc char[length];
        baseFolder.CopyTo(buffer);
        int index = baseFolder.Length;
        buffer[index] = Path.DirectorySeparatorChar;
        ++index;
        path.CopyTo(buffer[index..]);
        return buffer.ToString();
#endif
    }

    /// <summary>
    /// Combines three path segments.
    /// </summary>
    /// <param name="baseFolder">The first part of the path. Can be empty.</param>
    /// <param name="path1">The second part of the path.</param>>
    /// <param name="path2">The third part of the path.</param>>
    public static string Combine(ReadOnlySpan<char> baseFolder, ReadOnlySpan<char> path1, ReadOnlySpan<char> path2)
    {
#if NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
        return Path.Join(baseFolder, path1, path2);
#else
        if (baseFolder.Length == 0)
            return Combine(path1, path2);
        if (path1.Length == 0)
            return Combine(baseFolder, path2);
        if (path2.Length == 0)
            return Combine(baseFolder, path1);

        TrimSeparatorsFromCombiningPaths(ref baseFolder, ref path2);
        TrimSeparatorsFromPathEnds(ref path1);

        int length = baseFolder.Length + 1 + path1.Length + 1 + path2.Length;
        if (length > 260)
        {
            return Path.GetFullPath(Path.Combine(baseFolder.ToString(), path1.ToString(), path2.ToString()));
        }

        Span<char> buffer = stackalloc char[length];
        baseFolder.CopyTo(buffer);
        int index = baseFolder.Length;
        buffer[index] = Path.DirectorySeparatorChar;
        ++index;
        path1.CopyTo(buffer[index..]);
        index += path1.Length;
        buffer[index] = Path.DirectorySeparatorChar;
        ++index;
        path2.CopyTo(buffer[index..]);
        return buffer.ToString();
#endif
    }

    /// <summary>
    /// Combines four path segments.
    /// </summary>
    /// <param name="baseFolder">The first part of the path. Can be empty.</param>
    /// <param name="path1">The second part of the path.</param>>
    /// <param name="path2">The third part of the path.</param>>
    /// <param name="path3">The fourth part of the path.</param>>
    public static string Combine(ReadOnlySpan<char> baseFolder, ReadOnlySpan<char> path1, ReadOnlySpan<char> path2, ReadOnlySpan<char> path3)
    {
#if NETCOREAPP3_0_OR_GREATER
        return Path.Join(baseFolder, path1, path2, path3);
#else
        if (baseFolder.Length == 0)
            return Combine(path1, path2, path3);
        if (path1.Length == 0)
            return Combine(baseFolder, path2, path3);
        if (path2.Length == 0)
            return Combine(baseFolder, path1, path3);
        if (path3.Length == 0)
            return Combine(baseFolder, path1, path2);

        TrimSeparatorsFromCombiningPaths(ref baseFolder, ref path3);
        TrimSeparatorsFromPathEnds(ref path1);
        TrimSeparatorsFromPathEnds(ref path2);

        int length = baseFolder.Length + 1 + path1.Length + 1 + path2.Length + 1 + path3.Length;
        if (length > 260)
        {
            return Path.GetFullPath(Path.Combine(baseFolder.ToString(), path1.ToString(), path2.ToString()));
        }

        Span<char> buffer = stackalloc char[length];
        baseFolder.CopyTo(buffer);
        int index = baseFolder.Length;
        buffer[index] = Path.DirectorySeparatorChar;
        ++index;
        path1.CopyTo(buffer[index..]);
        index += path1.Length;
        buffer[index] = Path.DirectorySeparatorChar;
        ++index;
        path2.CopyTo(buffer[index..]);
        index += path2.Length;
        buffer[index] = Path.DirectorySeparatorChar;
        ++index;
        path3.CopyTo(buffer[index..]);
        return buffer.ToString();
#endif
    }

    /// <summary>
    /// Combines a folder to a file name, concatenating text to the end (usually a file extension).
    /// </summary>
    /// <param name="baseFolder">The first part of the path. Can be empty.</param>
    /// <param name="path">The second part of the path.</param>
    /// <param name="concatToFileName">Text to append to the end of <paramref name="path"/> before combining. Usually an extension.</param>
    /// <param name="insertBeforeExtension">Whether or not to insert <paramref name="concatToFileName"/> before <paramref name="path"/>'s extension.</param>
    public static string CombineAndConcat(
        ReadOnlySpan<char> baseFolder,
        ReadOnlySpan<char> path,
        ReadOnlySpan<char> concatToFileName,
        bool insertBeforeExtension = false)
    {
        ReadOnlySpan<char> tail = ReadOnlySpan<char>.Empty;
        
        if (insertBeforeExtension)
        {
            ReadOnlySpan<char> old = path;
            path = RemoveExtension(path);
            tail = old.Slice(path.Length);
        }

        TrimSeparatorsFromCombiningPaths(ref baseFolder, ref path);

        int length = baseFolder.Length + 1 + path.Length + concatToFileName.Length + tail.Length;

#if NET9_0_OR_GREATER
        CombinePathAndConcatState state;
        state.Base = baseFolder;
        state.Span = path;
        state.Concat = concatToFileName;
        state.Tail = tail;
        return string.Create(length, state, static (span, state) =>
        {
            Core(span, state.Base, state.Span, state.Concat, state.Tail);
        });
#elif NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
        unsafe
        {
            CombinePathAndConcatState state;
            state.Base = &baseFolder;
            state.Span = &path;
            state.Concat = &concatToFileName;
            state.Tail = &tail;
            return string.Create(length, state, static (span, state) =>
            {
                Core(span, *state.Base, *state.Span, *state.Concat, *state.Tail);
            });
        }
#else
        if (length > 256)
        {
            char[] buffer = new char[length];
            Core(buffer, baseFolder, path, concatToFileName, tail);
            return new string(buffer);
        }
        else
        {
            Span<char> buffer = stackalloc char[length];
            Core(buffer, baseFolder, path, concatToFileName, tail);
            return buffer.ToString();
        }
#endif

        static void Core(Span<char> buffer, ReadOnlySpan<char> baseFolder, ReadOnlySpan<char> path, ReadOnlySpan<char> concatToFileName, ReadOnlySpan<char> tail)
        {
            int index = baseFolder.Length;
            if (!baseFolder.IsEmpty)
            {
                baseFolder.CopyTo(buffer);
                buffer[index] = Path.DirectorySeparatorChar;
                ++index;
            }
            if (Path.DirectorySeparatorChar != '/')
            {
                ReplaceToSpan(path, buffer[index..], '/', Path.DirectorySeparatorChar);
            }
            else
            {
                path.CopyTo(buffer[index..]);
            }

            index += path.Length;

            concatToFileName.CopyTo(buffer[index..]);
            if (tail.IsEmpty)
                return;

            index += concatToFileName.Length;
            tail.CopyTo(buffer[index..]);
        }
    }

#if NET9_0_OR_GREATER
    private ref struct CombinePathAndConcatState
    {
        public ReadOnlySpan<char> Base;
        public ReadOnlySpan<char> Span;
        public ReadOnlySpan<char> Concat;
        public ReadOnlySpan<char> Tail;
    }
#elif NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
    private unsafe struct CombinePathAndConcatState
    {
        public ReadOnlySpan<char>* Base;
        public ReadOnlySpan<char>* Span;
        public ReadOnlySpan<char>* Concat;
        public ReadOnlySpan<char>* Tail;
    }
#endif

    internal static int CreateStablePathHash(ReadOnlySpan<char> path)
    {
        if (!IsCaseInsensitive)
        {
            return DoXxHash32(MemoryMarshal.Cast<char, byte>(path));
        }

        Span<byte> data = stackalloc byte[path.Length];
        for (int i = 0; i < path.Length; ++i)
        {
            char c = path[i];
            if (c > byte.MaxValue)
            {
                // non-ascii
                string p = path.ToString().ToLowerInvariant();
                return DoXxHash32(MemoryMarshal.Cast<char, byte>(p.AsSpan()));
            }

            if (c is >= 'A' and <= 'Z')
                data[i] = (byte)(c + 32);
            else
                data[i] = (byte)c;
        }

        return DoXxHash32(data);

        static int DoXxHash32(ReadOnlySpan<byte> data)
        {
            Span<byte> hash = stackalloc byte[4];
            XxHash32.Hash(data, hash);
            return MemoryMarshal.Read<int>(hash);
        }
    }


    public static string CombineWithUnixSeparators(ReadOnlySpan<char> p1, ReadOnlySpan<char> p2)
    {
        TrimSeparatorsFromCombiningPaths(ref p1, ref p2);

        if (p1.IsEmpty)
        {
            return p2.ToString();
        }

        if (p2.IsEmpty)
        {
            return p1.ToString();
        }

        int length = p1.Length + 1 + p2.Length;

#if NET9_0_OR_GREATER
        CombineWithUnixSeparatorsState state;
        state.P1 = p1;
        state.P2 = p2;
        return string.Create(length, state, static (span, state) =>
        {
            Core(span, state.P1, state.P2);
        });
#elif NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
        unsafe
        {
            CombineWithUnixSeparatorsState state;
            state.P1 = &p1;
            state.P2 = &p2;
            return string.Create(length, state, static (span, state) =>
            {
                Core(span, *state.P1, *state.P2);
            });
        }
#else
        if (length > 256)
        {
            char[] buffer = new char[length];
            Core(buffer, p1, p2);
            return new string(buffer);
        }
        else
        {
            Span<char> buffer = stackalloc char[length];
            Core(buffer, p1, p2);
            return buffer.ToString();
        }
#endif

        static void Core(Span<char> buffer, ReadOnlySpan<char> p1, ReadOnlySpan<char> p2)
        {
            ReplaceToSpan(p1, buffer, '\\', '/');
            buffer[p1.Length] = '/';
            ReplaceToSpan(p2, buffer.Slice(p1.Length + 1), '\\', '/');
        }
    }

#if NET9_0_OR_GREATER
    private ref struct CombineWithUnixSeparatorsState
    {
        public ReadOnlySpan<char> P1;
        public ReadOnlySpan<char> P2;
    }
#elif NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
    private unsafe struct CombineWithUnixSeparatorsState
    {
        public ReadOnlySpan<char>* P1;
        public ReadOnlySpan<char>* P2;
    }
#endif
}
