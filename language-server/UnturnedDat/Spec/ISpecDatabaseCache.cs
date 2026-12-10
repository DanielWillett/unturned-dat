using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnturnedDat.Data.Spec;

/// <summary>
/// Service responsible for managing a cache for database files so they don't have to be loaded from the internet each time.
/// </summary>
public interface ISpecDatabaseCache
{
    /// <summary>
    /// The root folder of this cache, if its a file cache.
    /// </summary>
    string? RootDirectory { get; }

    /// <summary>
    /// A lock that should be used when reading from or writing to files in <see cref="RootDirectory"/>.
    /// </summary>
    TfmLock? RootDirectoryLock { get; }

    /// <summary>
    /// Invoked just before the cache location is about to change. <see cref="RootDirectoryLock"/> is locked during the invocation of this event.
    /// </summary>
    event Action<string>? RootDirectoryAboutToChange;

    /// <summary>
    /// Invoked just after the cache location is has changed. <see cref="RootDirectoryLock"/> is locked during the invocation of this event.
    /// </summary>
    event Action<string>? RootDirectoryChanged;

    /// <summary>
    /// Save any new or updated files to the cache from the given <paramref name="database"/>.
    /// </summary>
    Task CacheNewFilesAsync(IAssetSpecDatabase database, CancellationToken token = default);
}