using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.LanguageServer.Files;

internal class DataLocationUtility : IObserver<IConfigurationSection>, IDisposable
{
    private readonly ILogger<DataLocationUtility> _logger;
    private IDisposable? _configObserverHandle;
    private string _previousCacheLocation;
    private bool _isConfigReady;

    public string ProgramDataPath { get; }

#if DEBUG
    public string DebugPath { get; }
#endif

    public string CacheLocation
    {
        get => _isConfigReady ? field : throw new InvalidOperationException("Configuration hasn't been received yet.");
        private set;
    }

    public bool IsReady => _isConfigReady;

    public event Action<string>? CacheLocationUpdated;
    public event Action<string>? CacheLocationAboutToUpdate;

    public Lock CacheUpdateLock { get; } = new Lock();

    public DataLocationUtility() : this(null!, NullLogger<DataLocationUtility>.Instance) { }

    [ActivatorUtilitiesConstructor]
    public DataLocationUtility(LanguageServerConfigurationManager configManager, ILogger<DataLocationUtility> logger)
    {
        _logger = logger;
        if (configManager == null)
        {
            ProgramDataPath = Environment.CurrentDirectory;
        }
        else
        {
            bool windows = OperatingSystem.IsWindows();
            if (windows || OperatingSystem.IsMacOS())
            {
                ProgramDataPath = Path.Combine(
                    Environment.GetFolderPath(
                        windows
                            ? Environment.SpecialFolder.CommonApplicationData
                            : Environment.SpecialFolder.InternetCache
                    ),
                    "unturned-dat"
                );
            }
            else
            {
                // Linux, FreeBSD
                ProgramDataPath = "/var/cache/unturned-dat";
            }

#if DEBUG
            // move the directory if the old one still exists
            string oldDir = ProgramDataPath.Replace("unturned-dat", "UnturnedAssetFileLsp");
            if (Directory.Exists(oldDir) && !Directory.Exists(ProgramDataPath))
            {
                Directory.Move(oldDir, ProgramDataPath);
            }
            else
            {
                OSPathHelper.CreateReadWriteDirectoryForAllUsers(ProgramDataPath);
            }
#else
            OSPathHelper.CreateReadWriteDirectoryForAllUsers(ProgramDataPath);
#endif
        }


#if DEBUG
        DebugPath = Path.Combine(ProgramDataPath, "Debug");
        OSPathHelper.CreateReadWriteDirectoryForAllUsersOnUnix(DebugPath);
#endif

        try
        {
            _previousCacheLocation = File.ReadAllText(Path.Combine(ProgramDataPath, "cache-location.txt"));
        }
        catch
        {
            _previousCacheLocation = Path.Combine(ProgramDataPath, "Cache");
        }

        CacheLocation = _previousCacheLocation;

        _configObserverHandle = configManager?.Subscribe(
            this,
            KnownOptions.CacheLocation
        );
    }

    void IObserver<IConfigurationSection>.OnCompleted() { }
    void IObserver<IConfigurationSection>.OnError(Exception error) { }
    void IObserver<IConfigurationSection>.OnNext(IConfigurationSection value)
    {
        _isConfigReady = true;
        string? cacheLocation = value[KnownOptions.CacheLocation];
        string defaultCacheLocation = Path.Combine(ProgramDataPath, "Cache");
        OSPathHelper.NormalizeDirectoryPath(ref cacheLocation);
        if (string.IsNullOrEmpty(cacheLocation))
        {
            cacheLocation = defaultCacheLocation;
        }

        lock (CacheUpdateLock)
        {
            try
            {
                CacheLocationAboutToUpdate?.Invoke(cacheLocation);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception thrown by handler while invoking CacheLocationAboutToUpdate.");
            }

            if (OSPathHelper.PathsEqual(cacheLocation, _previousCacheLocation))
            {
                try
                {
                    OSPathHelper.CreateReadWriteDirectoryForAllUsers(cacheLocation);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to create cache at location \"{0}\", falling back to default.", cacheLocation);
                    CacheLocation = defaultCacheLocation;
                    OSPathHelper.CreateReadWriteDirectoryForAllUsers(CacheLocation);
                }
            }
            else
            {
                if (Directory.Exists(_previousCacheLocation))
                {
                    MoveDir(_previousCacheLocation, cacheLocation);
                }

                _previousCacheLocation = cacheLocation;
            }

            try
            {
                File.WriteAllText(Path.Combine(ProgramDataPath, "cache-location.txt"), cacheLocation);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to write cache location to cache-location.txt.");
            }

            CacheLocation = cacheLocation;

            try
            {
                CacheLocationUpdated?.Invoke(cacheLocation);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception thrown by handler while invoking CacheLocationUpdated.");
            }
        }
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _configObserverHandle, null)?.Dispose();
    }

    private void MoveDir(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
        }
        catch (IOException)
        {
            // either moving to a different drive or destination already exists
            MoveDirSlow(from, to);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error moving directory {0} -> {1}.", from, to);
        }
    }

    private void MoveDirSlow(string from, string to)
    {
        try
        {
            OSPathHelper.CreateReadWriteDirectoryForAllUsers(to);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating destination directory at {0}.", to);
        }

        try
        {
            foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    File.Move(file, Path.Join(to, Path.GetFileName(file.AsSpan())), overwrite: false);
                }
                catch (IOException)
                {
                    // file exists
                }
            }

            foreach (string dir in Directory.EnumerateDirectories(from, "*", SearchOption.TopDirectoryOnly))
            {
                MoveDir(dir, Path.Join(to, Path.GetFileName(dir.AsSpan())));
            }
        }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error moving directory {0} -> {1}.", from, to);
        }
    }
}