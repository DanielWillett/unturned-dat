using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.LanguageServer.Files;

namespace UnturnedDat.LanguageServer.Project;

internal sealed class LspProjectFileProvider : IProjectFileProvider, IDisposable, IObserver<IConfigurationSection>
{
    private readonly Lazy<IParsingServices> _services;
    private readonly IAssetSpecDatabase _database;
    private readonly ILogger<LspProjectFileProvider> _logger;
    private readonly LanguageServerConfigurationManager _configManager;
    private readonly DataLocationUtility _pathUtil;
    private readonly LspWorkspaceEnvironment? _workspace;

    private IDisposable? _configObserverHandle;
    private PropertyOrderFile? _globalProjectFileOrderfile;

    private ProjectFile _globalProjectFile;
    private CancellationTokenSource? _projectFileUpdatedCts;
    private Uri? _projectFileUrl;
    private DateTime _lastDownload;
    private HttpClient? _httpClient;

    private int _hasGlobalProjectFile;

    internal LspProjectFileProvider(
        Lazy<IParsingServices> services,
        IAssetSpecDatabase database,
        ILogger<LspProjectFileProvider> logger,
        LanguageServerConfigurationManager configManager,
        DataLocationUtility pathUtil,
        LspWorkspaceEnvironment? workspace = null)
    {
        _services = services;
        _database = database;
        _logger = logger;
        _configManager = configManager;
        _pathUtil = pathUtil;
        _workspace = workspace;
        ApplyGlobalProjectFile(null);
        _hasGlobalProjectFile = 0;
    }
    void IObserver<IConfigurationSection>.OnCompleted() { }
    void IObserver<IConfigurationSection>.OnError(Exception error) { }
    void IObserver<IConfigurationSection>.OnNext(IConfigurationSection value)
    {
        string? globalFile = value[KnownOptions.GlobalProjectFile];

        OSPathHelper.NormalizeFilePath(ref globalFile);

        if (!string.IsNullOrEmpty(globalFile))
        {
            _logger.LogInformation("Loading configured global project file from {0}...", globalFile);
            if (File.Exists(globalFile))
            {
                try
                {
                    string text = File.ReadAllText(globalFile);
                    if (UpdateGlobalProjectFileText(globalFile, text))
                    {
                        return;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error reading global project file at {0}.", globalFile);
                }
            }
            else if (Uri.TryCreate(globalFile, UriKind.Absolute, out Uri? uri))
            {
                if (_globalProjectFile != null && uri == _projectFileUrl && _lastDownload != default && (DateTime.UtcNow - _lastDownload).TotalSeconds < 15)
                {
                    _logger.LogDebug("Skipping checking for an updated global project file at {0}, since it was already recently requested.", uri);
                    return;
                }
                
                if (uri.Scheme is "http" or "https")
                {
                    _projectFileUrl = uri;
                    _lastDownload = DateTime.UtcNow;
                    Task.Run(async () =>
                    {
                        CancellationTokenSource cts = new CancellationTokenSource();
                        CancellationTokenSource? oldCts = Interlocked.Exchange(ref _projectFileUpdatedCts, cts);
                        if (oldCts != null)
                        {
                            await oldCts.CancelAsync();
                            oldCts.Dispose();
                        }

                        try
                        {
                            await DownloadProjectFileFromUriAsync(uri, cts.Token);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Error downloading global project file from {0}.", uri);
                            ApplyGlobalProjectFile(null);
                        }
                        finally
                        {
                            Interlocked.CompareExchange(ref _projectFileUpdatedCts, null, cts);
                            cts.Dispose();
                        }
                    });
                    return;
                }

                _logger.LogError("Unsupported URI type for global project file: {0}.", uri);
            }
            else
            {
                _logger.LogError("Invalid URI for global project file: {0}.", uri);
            }
        }

        ApplyGlobalProjectFile(null);
    }

    [MemberNotNull(nameof(_globalProjectFile))]
    private void ApplyGlobalProjectFile(ProjectFile? file)
    {
        _globalProjectFile = file ?? new ProjectFile(string.Empty);

        if (_globalProjectFile.GuidStyle == null)
        {
            string? guidStyle = _configManager.Section[KnownOptions.GuidStyle];
            _globalProjectFile.GuidStyle = ProjectFileType.TryParseGuidType(guidStyle, out GuidStyle s) ? s : 0;
        }

        if (_globalProjectFile.KeywordCasingStyle == null)
        {
            string? keywordStyle = _configManager.Section[KnownOptions.KeywordStyle];
            _globalProjectFile.KeywordCasingStyle = ProjectFileType.TryParseKeywordStyle(keywordStyle, out KeywordCasingStyle s) ? s : 0;
        }

        if (!string.IsNullOrEmpty(_globalProjectFile.Orderfile))
        {
            if (_globalProjectFile.IsFromWeb)
            {
                // todo support URLs.
            }
            else
            {
                if (File.Exists(_globalProjectFile.Orderfile))
                {
                    StaticSourceFile orderfile = StaticSourceFile.FromOtherFile(_globalProjectFile.Orderfile, _database);
                    if (PropertyOrderFile.TryReadFromFile(_database, orderfile.SourceFile, out PropertyOrderFile? globalOrderfile, _database.GlobalOrderFile))
                    {
                        _globalProjectFileOrderfile = globalOrderfile;
                    }
                }
            }
        }

        _hasGlobalProjectFile = 2;
    }

    private string CacheDataPath => Path.Combine(_pathUtil.CacheLocation, "Global Project File.txt");
    private string CacheFilePath => Path.Combine(_pathUtil.CacheLocation, "Global Project File.udatproj");

    private async Task DownloadProjectFileFromUriAsync(Uri uri, CancellationToken token = default)
    {
        HttpClient? webClient = _httpClient;
        if (webClient == null)
        {
            webClient = new HttpClient();
            HttpClient? oldClient = Interlocked.CompareExchange(ref _httpClient, webClient, null);
            if (oldClient != null)
            {
                webClient.Dispose();
                webClient = oldClient;
            }
        }

        bool useCache = true;
        while (true)
        {
            string? etag = null;
            string uriStr = uri.ToString();
            if (useCache)
            {
                lock (_pathUtil.CacheUpdateLock)
                {
                    try
                    {
                        string[] lines = File.ReadAllLines(CacheDataPath);
                        if (lines.Length >= 2 && lines[0].Equals(uriStr, OSPathHelper.PathComparison))
                        {
                            etag = lines[1];
                        }
                    }
                    catch (FileNotFoundException) { }
                    catch (DirectoryNotFoundException) { }

                    useCache = File.Exists(CacheFilePath);
                }
            }

            HttpRequestMessage message = new HttpRequestMessage(HttpMethod.Get, uri);
            if (useCache && !string.IsNullOrEmpty(etag))
            {
                message.Headers.Add("If-None-Match", etag);
            }

            HttpResponseMessage response = await webClient.GetAsync(uri, HttpCompletionOption.ResponseContentRead, token);
            if (useCache && response.StatusCode == HttpStatusCode.NotModified)
            {
                string text, path;
                lock (_pathUtil.CacheUpdateLock)
                {
                    path = CacheFilePath;
                    text = File.ReadAllText(path);
                }
                _logger.LogDebug("Loaded global project file from cache since \"{0}\" returned 304.", uri);
                if (!UpdateGlobalProjectFileText(path, text, isFromWeb: true))
                {
                    _logger.LogWarning("Failed to read global project file from cache. Retrying without reading from cache...");
                    useCache = false;
                    continue;
                }
            }
            else if (response.IsSuccessStatusCode)
            {
                string text = await response.Content.ReadAsStringAsync(token);
                etag = response.Headers.ETag?.ToString();
                bool cached = false;
                string cacheFilePath;
                lock (_pathUtil.CacheUpdateLock)
                {
                    cacheFilePath = CacheFilePath;
                    for (int i = 0; i < 10; ++i)
                    {
                        try
                        {
                            if (!string.IsNullOrEmpty(etag))
                            {
                                File.WriteAllText(CacheDataPath, $"{uriStr}{Environment.NewLine}{etag}");
                                File.WriteAllText(cacheFilePath, text);
                                _logger.LogDebug("Saved global project file from \"{0}\" to cache.", uri);
                                cached = true;
                            }
                            else
                            {
                                try
                                {
                                    File.Delete(CacheDataPath);
                                }
                                catch (FileNotFoundException) { }
                                catch (DirectoryNotFoundException) { }
                                try
                                {
                                    File.Delete(cacheFilePath);
                                }
                                catch (FileNotFoundException) { }
                                catch (DirectoryNotFoundException) { }
                            }
                        }
                        catch (IOException ex) when (/* sharing violation: */ ex.HResult is -2147024864 /* Windows */ or 11 /* Unix */)
                        {
                            Thread.Sleep(Random.Shared.Next(25, 150));
                            _logger.LogWarning("Failed to write to global project file cache... retrying ({n}/10).", i + 1);
                            continue;
                        }

                        break;
                    }
                }

                UpdateGlobalProjectFileText(cached ? cacheFilePath : string.Empty, text, isFromWeb: true);
            }
            else if (useCache)
            {
                useCache = false;
                continue;
            }

            break;
        }

        if (_globalProjectFile == null)
        {
            ApplyGlobalProjectFile(null);
        }
    }

    [MemberNotNullWhen(true, nameof(_globalProjectFile))]
    private bool UpdateGlobalProjectFileText(string path, string text, bool isFromWeb = false)
    {
        StaticSourceFile sourceFile = StaticSourceFile.FromOtherFile(path, text, _database);

        FileEvaluationContext ctx = new FileEvaluationContext(_services.Value, sourceFile.SourceFile, AssetDatPropertyPosition.Root);

        if (!ProjectFile.TryReadFromFile(ref ctx, out ProjectFile? file))
        {
            return false;
        }

        if (isFromWeb)
            file.IsFromWeb = true;
        ApplyGlobalProjectFile(file);
        return true;
    }

    /// <inheritdoc />
    public IEnumerable<ProjectFile> EnumerateProjectFiles(IWorkspaceFile? fileContext)
    {
        CheckHasGlobalProjectFile();
        return [ _globalProjectFile ];
    }

    /// <inheritdoc />
    public IPropertyOrderFile GetScaffoldedOrderfile(IWorkspaceFile? fileContext)
    {
        CheckHasGlobalProjectFile();
        return _globalProjectFileOrderfile ?? _database.GlobalOrderFile;
    }

    /// <inheritdoc />
    public T? AggregateProjectFiles<T>(IWorkspaceFile? fileContext, Func<ProjectFile, T?> selector)
        where T : class?
    {
        CheckHasGlobalProjectFile();
        if (fileContext != null && _workspace != null)
        {
            string filePath = fileContext.File;
            lock (_workspace.WorkspaceFoldersLock)
            {
                foreach (WorkspaceFolderTracker tracker in _workspace.WorkspaceFolders.Values)
                {
                    if (!tracker.ContainsFile(filePath))
                        continue;

                    lock (tracker.ProjectFileLock)
                    {
                        foreach (LspProjectFile uDatProj in tracker.ProjectFiles)
                        {
                            if (!OSPathHelper.Contains(uDatProj.FolderPath, filePath))
                                continue;

                            T? val = selector(uDatProj);
                            if (val != null)
                                return val;
                        }
                    }
                }
            }
        }

        return selector(_globalProjectFile);
    }

    /// <inheritdoc />
    public T? AggregateProjectFiles<T>(IWorkspaceFile? fileContext, Func<ProjectFile, T?> selector)
        where T : struct
    {
        CheckHasGlobalProjectFile();
        if (fileContext != null && _workspace != null)
        {
            string filePath = fileContext.File;
            lock (_workspace.WorkspaceFoldersLock)
            {
                foreach (WorkspaceFolderTracker tracker in _workspace.WorkspaceFolders.Values)
                {
                    if (!tracker.ContainsFile(filePath))
                        continue;

                    lock (tracker.ProjectFileLock)
                    {
                        foreach (LspProjectFile uDatProj in tracker.ProjectFiles)
                        {
                            if (!OSPathHelper.Contains(uDatProj.FolderPath, filePath))
                                continue;

                            T? val = selector(uDatProj);
                            if (val.HasValue)
                                return val;
                        }
                    }
                }
            }
        }

        return selector(_globalProjectFile);
    }

    private void CheckHasGlobalProjectFile()
    {
        switch (Interlocked.CompareExchange(ref _hasGlobalProjectFile, 1, 0))
        {
            case 1:
                SpinWait.SpinUntil(() => _hasGlobalProjectFile == 2, TimeSpan.FromSeconds(3));
                return;

            case 2:
                return;
        }

        _configObserverHandle = _configManager.Subscribe(this, KnownOptions.GlobalProjectFile);
        ((IObserver<IConfigurationSection>)this).OnNext(_configManager.Section);
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _configObserverHandle, null)?.Dispose();
        Interlocked.Exchange(ref _httpClient, null)?.Dispose();
    }
}
