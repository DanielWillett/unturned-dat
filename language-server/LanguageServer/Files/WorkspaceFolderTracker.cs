using Microsoft.Extensions.Logging;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Collections.Immutable;
using UnturnedDat.Data.Utility;
using UnturnedDat.LanguageServer.Project;
using FileSystemWatcher = System.IO.FileSystemWatcher;

namespace UnturnedDat.LanguageServer.Files;

internal class WorkspaceFolderTracker : IDisposable
{
    private readonly ILogger _logger;
    private FileSystemWatcher? _watcher;
    internal Lock ProjectFileLock;

    public string Name { get; }
    public string FilePath { get; }
    public DocumentUri Uri { get; }
    public WorkspaceFolder? Folder { get; }
    public bool IsActive { get; }

    /// <summary>
    /// All project files in this workspace.
    /// </summary>
    /// <remarks>Sorted by file path length descending.</remarks>
    public ImmutableArray<LspProjectFile> ProjectFiles { get; internal set; }

    internal bool IsWatchedByClient { get; set; }

    public event Action<WorkspaceFolderTracker, string>? FileDeleted;
    public event Action<WorkspaceFolderTracker, string>? FileCreated;
    public event Action<WorkspaceFolderTracker, string>? FileUpdated;
    public event Action<WorkspaceFolderTracker, string, string>? FileRenamed;

    public WorkspaceFolderTracker(DocumentUri uri, WorkspaceFolder? folder, bool isWatchedByClient, ILogger logger)
    {
        _logger = logger;
        ProjectFileLock = new Lock();
        Folder = folder;
        Uri = uri;
        IsActive = string.Equals(uri.Scheme, "file", StringComparison.OrdinalIgnoreCase);
        FilePath = IsActive ? Path.GetFullPath(uri.GetFileSystemPath()) : uri.ToUnencodedString();
        Name = folder?.Name ?? Path.GetFileName(FilePath);
        IsWatchedByClient = isWatchedByClient;
        
        if (isWatchedByClient)
            return;

        _watcher = new FileSystemWatcher(FilePath, "*.*");
        try
        {
            _watcher.NotifyFilter = NotifyFilters.LastWrite
                                   | NotifyFilters.FileName
                                   | NotifyFilters.DirectoryName
                                   | NotifyFilters.CreationTime;
            _watcher.IncludeSubdirectories = true;
            _watcher.EnableRaisingEvents = true;

            _watcher.Changed += FileWatcherFileUpdated;
            _watcher.Deleted += FileWatcherFileRemoved;
            _watcher.Created += FileWatcherFileCreated;
            _watcher.Renamed += FileWatcherFileRenamed;
        }
        catch
        {
            _watcher.Dispose();
            throw;
        }
    }

    private void FileWatcherFileCreated(object sender, FileSystemEventArgs e)
    {
        FileCreated?.Invoke(this, e.FullPath);
    }

    private void FileWatcherFileRenamed(object sender, RenamedEventArgs e)
    {
        FileRenamed?.Invoke(this, e.OldFullPath, e.FullPath);
    }

    private void FileWatcherFileRemoved(object sender, FileSystemEventArgs e)
    {
        FileDeleted?.Invoke(this, e.FullPath);
    }

    private void FileWatcherFileUpdated(object sender, FileSystemEventArgs e)
    {
        FileUpdated?.Invoke(this, e.FullPath);
    }

    internal void ConsumeChange(string fileName, FileChangeType changeType)
    {
        if (Path.DirectorySeparatorChar == '\\')
            fileName = fileName.Replace('/', '\\');

        switch (changeType)
        {
            case FileChangeType.Deleted:
                FileDeleted?.Invoke(this, fileName);
                break;

            case FileChangeType.Changed:
                FileUpdated?.Invoke(this, fileName);
                break;

            case FileChangeType.Created:
                FileCreated?.Invoke(this, fileName);
                break;
        }
    }

    public IEnumerable<string> EnumerateFiles(string pattern)
    {
        if (!IsActive)
        {
            return Enumerable.Empty<string>();
        }

        try
        {
            return Directory.EnumerateFiles(FilePath, pattern, SearchOption.AllDirectories);
        }
        catch (DirectoryNotFoundException)
        {
            _logger.LogWarning("Workspace no longer exists: \"{0}\".", Uri);
        }
        catch (SystemException ex)
        {
            _logger.LogWarning(ex, "Error enumerating files for workspace: \"{0}\". Ignoring files.", Uri);
        }

        return Enumerable.Empty<string>();
    }

    public bool ContainsFile(string file)
    {
        return IsActive && OSPathHelper.Contains(FilePath, file);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Interlocked.Exchange(ref _watcher, null)?.Dispose();
    }

    internal void AddProjectFileLocked(LspProjectFile file)
    {
        int l = file.FilePath.Length;
        ImmutableArray<LspProjectFile> lspProjectFiles = ProjectFiles;
        for (int i = 0; i < lspProjectFiles.Length; ++i)
        {
            if (lspProjectFiles[i].FilePath.Length >= l)
                continue;

            ProjectFiles = lspProjectFiles.Insert(i, file);
            return;
        }

        ProjectFiles = lspProjectFiles.Add(file);
    }

    internal void RemoveProjectFileLocked(int index)
    {
        ImmutableArray<LspProjectFile> lspProjectFiles = ProjectFiles;
        if (index < 0 || index >= lspProjectFiles.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        ProjectFiles = lspProjectFiles.Length == 1
            ? ImmutableArray<LspProjectFile>.Empty
            : lspProjectFiles.RemoveAt(index);
    }

    internal int IndexOfProjectFileLocked(string fileName)
    {
        // assume: lock (tracker.ProjectFileLock) {

        return GetProjectFile(fileName, out _);
    }

    public LspProjectFile? GetProjectFile(string fileName)
    {
        return GetProjectFile(fileName, out LspProjectFile? file) >= 0 ? file : null;
    }

    private int GetProjectFile(string fileName, out LspProjectFile? file)
    {
        ImmutableArray<LspProjectFile> projectFiles = ProjectFiles;
        int low = 0, high = projectFiles.Length - 1;
        while (low <= high)
        {
            int mid = low + (high - low) / 2;
            LspProjectFile midVal = projectFiles[mid];
            if (string.Equals(fileName, midVal.FilePath, OSPathHelper.PathComparison))
            {
                file = midVal;
                return mid;
            }

            if (midVal.FilePath.Length > fileName.Length)
            {
                high = mid;
            }
            else if (midVal.FilePath.Length < fileName.Length)
            {
                low = mid;
            }
            else
            {
                // check surrounding with the same file length
                for (int i = mid + 1; i < projectFiles.Length && projectFiles[i].FolderPath.Length == fileName.Length; ++i)
                {
                    if (!string.Equals(fileName, midVal.FilePath, OSPathHelper.PathComparison))
                        continue;

                    file = projectFiles[i];
                    return i;
                }
                for (int i = mid - 1; i >= 0 && projectFiles[i].FolderPath.Length == fileName.Length; --i)
                {
                    if (!string.Equals(fileName, midVal.FilePath, OSPathHelper.PathComparison))
                        continue;

                    file = projectFiles[i];
                    return i;
                }

                break;
            }
        }

        file = null;
        return -1;
    }

}