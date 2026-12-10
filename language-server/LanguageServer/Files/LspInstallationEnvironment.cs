using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.LanguageServer.Files;

internal class LspInstallationEnvironment : InstallationEnvironment, IObserver<IConfigurationSection>
{
    private readonly InstallDirUtility _installDir;
    private readonly LspWorkspaceEnvironment _workspace;
    private bool _hasEvents;
    private IDisposable? _configObserverHandle;

    public LspInstallationEnvironment(
        InstallDirUtility installDir,
        IAssetSpecDatabase database,
        ILoggerFactory loggerFactory,
        LanguageServerConfigurationManager configManager,
        LspWorkspaceEnvironment workspace)
        : base(database, loggerFactory, workspace)
    {
        _installDir = installDir;
        _workspace = workspace;

        _configObserverHandle = configManager.Subscribe(this, KnownOptions.EnableBundleFeatures);
    }

    internal void Init()
    {
        if (_installDir.TryGetInstallDirectory(out GameInstallDir installDir))
        {
            this.AddUnturnedSearchableDirectories(installDir);
        }

        _hasEvents = true;
        _workspace.WorkspaceFolderAdded += OnWorkspaceFolderAdded;
        _workspace.WorkspaceFolderRemoved += OnWorkspaceFolderRemoved;

        lock (_workspace.WorkspaceFoldersLock)
        {
            foreach (WorkspaceFolderTracker folder in _workspace.WorkspaceFolders.Values)
            {
                OnWorkspaceFolderAdded(folder);
            }
        }

        using IDisposable? scope = Logger.BeginScope("Source directories");
        Logger.LogInformation("Source directories: ");
        foreach (string dir in SourceDirectories)
        {
            Logger.LogInformation(dir);
        }
    }

    void IObserver<IConfigurationSection>.OnCompleted() { }
    void IObserver<IConfigurationSection>.OnError(Exception error) { }
    void IObserver<IConfigurationSection>.OnNext(IConfigurationSection value)
    {
        BundleFeaturesEnabled = value.GetValue(KnownOptions.EnableBundleFeatures, true);
    }

    protected override void Dispose(bool disposing)
    {
        Interlocked.Exchange(ref _configObserverHandle, null)?.Dispose();

        if (disposing && _hasEvents)
        {
            _hasEvents = false;
            _workspace.WorkspaceFolderAdded -= OnWorkspaceFolderAdded;
            _workspace.WorkspaceFolderRemoved -= OnWorkspaceFolderRemoved;
        }

        base.Dispose(disposing);
    }

    private void OnWorkspaceFolderAdded(WorkspaceFolderTracker obj)
    {
        AddSearchableDirectoryIfExists(obj.FilePath);
    }

    private void OnWorkspaceFolderRemoved(WorkspaceFolderTracker obj)
    {
        RemoveSearchableDirectory(obj.FilePath);
    }
}
