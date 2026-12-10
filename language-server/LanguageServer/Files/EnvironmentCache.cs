using UnturnedDat.Data.Spec;

namespace UnturnedDat.LanguageServer.Files;

internal class EnvironmentCache : ISpecDatabaseCache
{
    private readonly DataLocationUtility _pathUtil;

    public string RootDirectory => _pathUtil.CacheLocation;
    public Lock RootDirectoryLock => _pathUtil.CacheUpdateLock;
    public event Action<string>? RootDirectoryAboutToChange;
    public event Action<string>? RootDirectoryChanged;

    internal static EnvironmentCache CreateEmpty()
    {
        return new EnvironmentCache(new DataLocationUtility());
    }

    public EnvironmentCache(DataLocationUtility pathUtil)
    {
        _pathUtil = pathUtil;
        _pathUtil.CacheLocationAboutToUpdate += OnCacheLocationAboutToUpdate;
        _pathUtil.CacheLocationUpdated += OnCacheLocationUpdated;
    }

    private void OnCacheLocationAboutToUpdate(string obj)
    {
        RootDirectoryAboutToChange?.Invoke(obj);
    }

    private void OnCacheLocationUpdated(string obj)
    {
        RootDirectoryChanged?.Invoke(obj);
    }

    public Task CacheNewFilesAsync(IAssetSpecDatabase database, CancellationToken token = default)
    {
        // note: moved to using 304 Not Modified for caches instead of pulling the commit hash from the API
        //       not sure if this is better or not but I think it will be more consistant
        //       and simpler from a developer standpoint

        // ill leave this function here in case I need it in the future
        // also it could be useful for other implementations

        return Task.CompletedTask;
    }
}