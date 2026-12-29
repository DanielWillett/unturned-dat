using System;
using System.IO;
using System.Runtime.InteropServices;

namespace UnturnedDat.Data.Utility;

#if LSP_INTERNAL
[Microsoft.CodeAnalysis.Embedded]
#endif
internal static class FileHelper
{
    // wtf microsoft
    private static readonly DateTime FileNotExistsWriteTimeReturnValue = new DateTime(1601, 01, 01, 00, 00, 00);

    public static DateTime DtMax(DateTime a, DateTime b)
    {
        return a > b ? a : b;
    }

    public static DateTime DtMin(DateTime a, DateTime b)
    {
        return a < b ? a : b;
    }

    public static DateTime GetLastWriteTimeUTCSafe(string? file, DateTime defaultValue)
    {
        if (file == null)
            return defaultValue;

        DateTime dt;
        try
        {
            dt = File.GetLastWriteTimeUtc(file);
        }
        catch
        {
            return defaultValue;
        }

        return dt == FileNotExistsWriteTimeReturnValue ? defaultValue : dt;
    }

    public static DateTime GetLastAccessTimeUTCSafe(string? file, DateTime defaultValue)
    {
        if (file == null)
            return defaultValue;

        DateTime dt;
        try
        {
            dt = File.GetLastAccessTimeUtc(file);
        }
        catch
        {
            return defaultValue;
        }

        return dt == FileNotExistsWriteTimeReturnValue ? defaultValue : dt;
    }

    public static bool HasSpaceToStoreBytesAt(string fileLocation, long byteCount)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            fileLocation = Path.GetPathRoot(fileLocation)!;
        }

        return new DriveInfo(fileLocation).AvailableFreeSpace >= byteCount;
    }
}