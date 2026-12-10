using AssetsTools.NET;
using AssetsTools.NET.Extra;
using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Contracts;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Project;

internal class InstallationEnvironmentAssetBundleCache : IDisposable
{
    private static readonly DateTime ReadmeLastModified = new DateTime(2026, 9, 20, 10, 00, 00, DateTimeKind.Utc);
    private static readonly TimeSpan BundlesKeepCacheTime = TimeSpan.FromDays(31);

    private readonly InstallationEnvironment _environment;
    private readonly ILoggerFactory _loggerFactory;

    private readonly ISpecDatabaseCache? _cache;

    private delegate void EditManifest<TState>(ref TState state, FileStream fs)
#if NET9_0_OR_GREATER
        where TState : allows ref struct
#endif
    ;

    [field: AllowNull, MaybeNull]
    private ILogger<InstallationEnvironmentAssetBundleCache> Logger
        => field ??= _loggerFactory.CreateLogger<InstallationEnvironmentAssetBundleCache>();

    internal TfmLock? CacheLock => _cache?.RootDirectoryLock;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public InstallationEnvironmentAssetBundleCache(InstallationEnvironment env, ILoggerFactory loggerFactory, IAssetSpecDatabase database)
    {
        _environment = env;
        _loggerFactory = loggerFactory;
        _cache = (database.ReadContext as SpecificationFileReader)?.Cache;

        if (_cache == null)
            return;

        _cache.RootDirectoryAboutToChange += OnCacheDirectoryAboutToChange;
        _cache.RootDirectoryChanged += OnCacheDirectoryChanged;
    }

    private void OnCacheDirectoryChanged(string obj)
    {
        CheckForOutdatedCaches();
        WriteReadme();
    }

    private void OnCacheDirectoryAboutToChange(string obj)
    {
        _environment.UnloadAllBundles();
    }

    private string? GetAssetsPath()
    {
        // assume lock (_config.RootDirectoryLock)

        string? path = _cache?.RootDirectory;
        return path == null ? null : Path.Combine(path, "Assets");
    }

    private void WriteReadme()
    {
        // assume lock (_config.RootDirectoryLock)

        string? path = GetAssetsPath();
        if (path == null)
            return;

        OSPathHelper.CreateReadWriteDirectoryForAllUsers(path);
        string readmePath = Path.Combine(path, "README.md");

        if (File.Exists(readmePath) && FileHelper.GetLastWriteTimeUTCSafe(readmePath, DateTime.MinValue) >= ReadmeLastModified)
            return;

        Directory.CreateDirectory(path);
        Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("UnturnedDat.Data.Project.InstallationEnvironmentAssetBundleCache_README.md");
        if (stream != null)
        {
            try
            {
                using FileStream fs = new FileStream(readmePath, FileMode.Create, FileAccess.Write, FileShare.Read, 1024, FileOptions.SequentialScan);
                stream.CopyTo(fs, 1024);
            }
            catch (Exception ex)
            {
#pragma warning disable CS8604 // Possible null reference argument.
                Logger.LogError(ex, "Error writing bundle cache README.");
#pragma warning restore CS8604
            }
        }
        else
        {
#pragma warning disable CS8604 // Possible null reference argument.
            Logger.LogWarning("Bundle cache README file not found in assembly.");
#pragma warning restore CS8604
        }
    }

    private void CheckForOutdatedCaches()
    {
        // assume lock (_config.RootDirectoryLock)

        string? path = GetAssetsPath();
        if (path == null)
            return;

        DateTime now = DateTime.UtcNow;
        try
        {
            foreach (string file in Directory.GetFiles(path, "*.unity3d", SearchOption.TopDirectoryOnly))
            {
                DateTime lastAccessTime = FileHelper.GetLastAccessTimeUTCSafe(file, DateTime.MinValue);
                if (lastAccessTime == DateTime.MinValue)
                    continue;

                if (now - lastAccessTime < BundlesKeepCacheTime)
                    continue;

                try
                {
                    File.Delete(file);
                    Logger.LogDebug("Deleted stale cache file \"{0}\" last accessed {1}.", Path.GetFileName(file), lastAccessTime.ToLocalTime());
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "Error deleting stale cache file: {0}.", Path.GetFileName(file));
                }
            }
        }
        catch (DirectoryNotFoundException) { }
    }

    /// <summary>
    /// Callers of this need to lock <see cref="CacheLock"/> and <see cref="InstallationEnvironment.AssetBundleLock"/>.
    /// </summary>
    internal AssetBundleFile? CreateBundleCacheFile(string bundleFile, string cacheLocation, BundleFileInstance file)
    {
        // assume lock (_config.RootDirectoryLock)

        string? dir = Path.GetDirectoryName(cacheLocation);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        const int tryCt = 10;
        for (int i = 0; i < tryCt; ++i)
        {
            // if multiple instances are running at once
            // sharing violations could occur, so keep retrying
            try
            {
                if (i == 0 || !File.Exists(cacheLocation))
                {
                    // 1024 is a bit over what the header uses up. can't find a way to calculate the exact header size.
                    long decompressedBytes = file.file.BlockAndDirInfo.BlockInfos.Sum(x => x.DecompressedSize) + 1024;

                    try
                    {
                        if (!FileHelper.HasSpaceToStoreBytesAt(cacheLocation, decompressedBytes))
                        {
                            Logger.LogWarning(
                                "Not enough storage to store decompressed bundle {0} at {1} ({2:0.#} MiB required). " +
                                "Bundle will be decompressed to memory, which could use a significant amount of RAM. " +
                                "Consider changing the cache location in configuration to another drive or freeing up space.",
                                Path.GetFileName(bundleFile),
                                cacheLocation,
                                decompressedBytes / 1048576d
                            );

                            file.file = BundleHelper.UnpackBundle(file.file);
                            return file.file;
                        }

                    }
                    catch (Exception ex)
                    {
                        Logger.LogWarning(
                            ex,
                            "Unable to check free disk space before decompressing bundle {0} to {1}. " +
                            "Assuming there's enough space.",
                            Path.GetFileName(bundleFile),
                            cacheLocation
                        );
                    }

                    /*
                     * This is a kinda hacky way to handle multiple clients accessing the same
                     * bundle file at the same time.
                     *
                     * After the first try, if the file exists, we can assume that another client
                     * already converted the file.
                     *
                     * We need to make 2 separate streams here because we can't allow 'fs' to lock
                     * the file the entire time the bundle is open.
                     *
                     *
                     * Unfortunately this means that while client A has the file open,
                     * client B will not be able to update the file. However client A should eventually
                     * update it so it's probably fine (hopefully).
                     *
                     */


                    using FileStream fs = new FileStream(
                        cacheLocation,
                        FileMode.Create,
                        FileAccess.ReadWrite,
                        FileShare.None,
                        16384,
                        FileOptions.SequentialScan
                    );

                    long bundleFileSize = new FileInfo(bundleFile).Length;
                    if (bundleFileSize > 20971520 /* 20 MiB */)
                    {
                        Logger.LogInformation(
                            "Unpacking bundle {0} ({1:0.#} MiB) bundleFileSize to cache. This may take some time for larger bundles.",
                            bundleFile,
                            bundleFileSize / 1048576d
                        );
                    }

                    AssetsFileWriter writer = new AssetsFileWriter(fs);
                    file.file.Unpack(writer);

                    writer.Dispose();
                }

                try
                {
                    File.SetLastAccessTimeUtc(cacheLocation, DateTime.UtcNow);
                }
                catch (Exception ex)
                {
                    Logger.LogDebug(ex, "Failed to update last access time for {0}.", cacheLocation);
                }

                FileStream readFs = new FileStream(
                    cacheLocation,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    4096,
                    FileOptions.RandomAccess
                );

                AssetBundleFile newFile;
                try
                {
                    newFile = new AssetBundleFile();
                    newFile.Read(new AssetsFileReader(readFs));
                }
                catch
                {
                    readFs.Dispose();
                    throw;
                }

                file.file.Close();
                file.file = newFile;
                return file.file;
            }
            catch (IOException ex) when (/* sharing violation: */ ex.HResult is -2147024864 /* Windows */ or 11 /* Unix */)
            {
                if (i == tryCt - 1)
                {
                    throw;
                }

#if NET6_0_OR_GREATER
                Thread.Sleep(Random.Shared.Next(250, 1000));
#else
                Thread.Sleep(new Random().Next(250, 1000));
#endif
            }
        }

        // unreachable
        return null;
    }

    internal bool ReadOrUpdateCachedFile(string sourceFile, Action<FileStream> writeStream, Action<FileStream>? readStream)
    {
        DateTime sourceFileLastModifiedUtc = FileHelper.GetLastWriteTimeUTCSafe(sourceFile, DateTime.MinValue);
        return ReadOrUpdateCachedFile(sourceFileLastModifiedUtc, sourceFile, writeStream, readStream);
    }

    internal bool ReadOrUpdateCachedFile(DateTime sourceFileLastModifiedUtc, string sourceFile, Action<FileStream> writeStream, Action<FileStream>? readStream)
    {
        bool needsCaching = false;

        TfmLock? @lock = _cache?.RootDirectoryLock;
        bool hasLock = false;
        PlatformLockHelper.EnterLockIfNotNull(@lock, ref hasLock);
        try
        {
            if (!TryGetPathToCacheNoLock(sourceFile, out string? bundlePath))
            {
                bundlePath = sourceFile;
            }
            else
            {
                DateTime cacheFileModified = FileHelper.GetLastWriteTimeUTCSafe(bundlePath, DateTime.MinValue);
                if (sourceFileLastModifiedUtc > cacheFileModified)
                {
                    needsCaching = true;
                }
            }

            if (needsCaching)
            {
                UpdateCachedFile(bundlePath, writeStream, readStream);
            }
        }
        finally
        {
            PlatformLockHelper.ExitLockIfTrue(hasLock, @lock);
        }

        return needsCaching;
    }

    private void UpdateCachedFile(string cacheLocation, Action<FileStream> writeStream, Action<FileStream>? readStream)
    {
        // assume lock (_cache.RootDirectoryLock)

        string? dir = Path.GetDirectoryName(cacheLocation);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        const int tryCt = 10;
        for (int i = 0; i < tryCt; ++i)
        {
            // if multiple instances are running at once
            // sharing violations could occur, so keep retrying
            try
            {
                if (i == 0 || !File.Exists(cacheLocation))
                {
                    // read comment in CreateBundleCacheFile

                    using FileStream fs = new FileStream(
                        cacheLocation,
                        FileMode.Create,
                        FileAccess.ReadWrite,
                        FileShare.None,
                        16384,
                        FileOptions.SequentialScan
                    );

                    writeStream(fs);
                }

                try
                {
                    File.SetLastAccessTimeUtc(cacheLocation, DateTime.UtcNow);
                }
                catch (Exception ex)
                {
                    Logger.LogDebug(ex, "Failed to update last access time for {0}.", cacheLocation);
                }

                if (readStream != null)
                {
                    using FileStream readFs = new FileStream(
                        cacheLocation,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read,
                        4096,
                        FileOptions.RandomAccess
                    );

                    readStream(readFs);
                }
            }
            catch (IOException ex) when (/* sharing violation: */ ex.HResult is -2147024864 /* Windows */ or 11 /* Unix */)
            {
                if (i == tryCt - 1)
                {
                    throw;
                }

#if NET6_0_OR_GREATER
                Thread.Sleep(Random.Shared.Next(250, 1000));
#else
                Thread.Sleep(new Random().Next(250, 1000));
#endif
            }
        }

        // unreachable
    }

    internal bool TryGetPathToCache(string bundle, [NotNullWhen(true)] out string? cache, string ext = ".unity3d")
    {
        TfmLock? @lock = _cache?.RootDirectoryLock;
        bool hasLock = false;
        try
        {
            PlatformLockHelper.EnterLockIfNotNull(@lock, ref hasLock);
            lock (_environment.AssetBundleLock)
            {
                return TryGetPathToCacheNoLock(bundle, out cache, ext);
            }
        }
        finally
        {
            PlatformLockHelper.ExitLockIfTrue(hasLock, @lock);
        }
    }

    /// <summary>
    /// Callers of this need to lock <see cref="CacheLock"/> and <see cref="InstallationEnvironment.AssetBundleLock"/>.
    /// </summary>
    internal bool TryGetPathToCacheNoLock(string bundleFile, [NotNullWhen(true)] out string? cache, string ext = ".unity3d")
    {
        // assume lock (_cache.RootDirectoryLock)

        string? path = GetAssetsPath();
        if (path == null)
        {
            cache = null;
            return false;
        }

        OSPathHelper.CreateReadWriteDirectoryForAllUsers(path);
        GetPathToCacheState s;
        string manifestFile = GetManifestFile(path, bundleFile, out string manifestFolder);

        s.BundleFile = bundleFile;
        s.CacheFile = manifestFolder;
        s.Extension = ext;
        s.RootFolder = path;

        try
        {
            ReadOrEditManifest(manifestFile, ref s, static (ref state, fs) =>
            {
                byte[] indexBytes = new byte[8];
                int size = fs.Read(indexBytes, 0, 8);
                if (size == 8)
                {
                    using StreamReader sr = new StreamReader(fs, Encoding.UTF8, false, 256, leaveOpen: true);
                    while (sr.ReadLine() is { } line)
                    {
                        if (line.Length == 0)
                            continue;

                        int pathEndIndex = line.IndexOf('\0');
                        if (pathEndIndex <= 0 || pathEndIndex == line.Length - 1)
                            continue;

                        ReadOnlySpan<char> cacheFile = line.AsSpan(0, pathEndIndex);
                        ReadOnlySpan<char> bundleFile = line.AsSpan(pathEndIndex + 1);
                        if (!bundleFile.Equals(state.BundleFile, OSPathHelper.PathComparison))
                            continue;

                        state.CacheFile = OSPathHelper.GetFullPath(cacheFile.ToString(), state.RootFolder);
                        return;
                    }
                }

                ulong index = BitConverter.ToUInt64(indexBytes, 0);
                ulong nextIndex = checked ( index + 1 );
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
                BitConverter.TryWriteBytes(indexBytes.AsSpan(), nextIndex);
#else
                indexBytes = BitConverter.GetBytes(nextIndex);
#endif
                fs.Seek(0L, SeekOrigin.Begin);
                fs.Write(indexBytes, 0, 8);

                string newCacheFile = state.CacheFile + "_" + nextIndex.ToString(CultureInfo.InvariantCulture) + state.Extension;

                state.CacheFile = newCacheFile;

                string relativeCacheFile = OSPathHelper.GetRelativePath(state.RootFolder, newCacheFile);

                int sz1 = Encoding.UTF8.GetByteCount(relativeCacheFile);
                int sz2 = Encoding.UTF8.GetByteCount(state.BundleFile);
                int sz = sz1 + 2 + sz2;
                byte[] buffer = new byte[sz];
                sz1 = Encoding.UTF8.GetBytes(relativeCacheFile, 0, relativeCacheFile.Length, buffer, 0);
                buffer[sz1] = (byte)'\0';
                sz2 = Encoding.UTF8.GetBytes(state.BundleFile, 0, state.BundleFile.Length, buffer, sz1 + 1);
                buffer[sz1 + 1 + sz2] = (byte)'\n';

                fs.Seek(0L, SeekOrigin.End);
                fs.Write(buffer, 0, sz1 + 2 + sz2);
            });
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error reading or updating cache manifest.");
        }

        if ((object?)s.CacheFile == manifestFolder)
        {
            cache = null;
            return false;
        }

        cache = s.CacheFile;
        return true;
    }

    private struct GetPathToCacheState
    {
        public string BundleFile;
        public string CacheFile;
        public string Extension;
        public string RootFolder;
    }

    [Pure]
    private static string GetManifestFile(string rootPath, string bundleFile, out string manifestFolder)
    {
        int hash = OSPathHelper.CreateStablePathHash(bundleFile);

        manifestFolder = Path.Combine(rootPath, hash.ToString("x8", CultureInfo.InvariantCulture));
        return manifestFolder + ".toc";
    }

    private static void ReadOrEditManifest<TState>(string manifestFile, ref TState state, EditManifest<TState> action)
    {
        // assume lock (_cache.RootDirectoryLock)

        string? dirName = Path.GetDirectoryName(manifestFile);
        if (!string.IsNullOrEmpty(dirName))
        {
            Directory.CreateDirectory(dirName);
        }
        const int tryCt = 4;
        for (int i = 0; i < tryCt; ++i)
        {
            // if multiple instances are running at once
            // sharing violations could occur, so keep retrying
            try
            {
                using FileStream fs = new FileStream(
                    manifestFile,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    256,
                    FileOptions.SequentialScan
                );

                action(ref state, fs);

                break;
            }
            catch (IOException ex) when (/* sharing violation: */ ex.HResult is -2147024864 /* Windows */ or 11 /* Unix */)
            {
                if (i == tryCt - 1)
                {
                    throw;
                }

#if NET6_0_OR_GREATER
                Thread.Sleep(Random.Shared.Next(50, 200));
#else
                Thread.Sleep(new Random().Next(50, 200));
#endif
            }
        }
    }

    public void Dispose()
    {
        if (_cache == null)
            return;

        _cache.RootDirectoryAboutToChange -= OnCacheDirectoryAboutToChange;
        _cache.RootDirectoryChanged -= OnCacheDirectoryChanged;
    }
}