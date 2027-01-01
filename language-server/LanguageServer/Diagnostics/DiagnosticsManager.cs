using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileSystemGlobbing;
using Microsoft.Extensions.FileSystemGlobbing.Abstractions;
using Microsoft.Extensions.Logging;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.WorkDone;
using System.Collections.Concurrent;
using UnturnedDat.Data.Analyzers;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Utility;
using UnturnedDat.LanguageServer.Files;
using UnturnedDat.LanguageServer.Handlers;
using UnturnedDat.LanguageServer.Utility;
// ReSharper disable InconsistentlySynchronizedField

namespace UnturnedDat.LanguageServer.Diagnostics;

/// <summary>
/// Handles keeping track of active files and publishing diagnostics.
/// </summary>
internal class DiagnosticsManager : IDisposable, IObserver<IConfigurationSection>
{
    private readonly OpenedFileTracker _fileTracker;
    private readonly UnturnedAssetFileSyncHandler _fileSync;
    private readonly LspWorkspaceEnvironment _workspaceEnvironment;
    private readonly ILanguageServerFacade _languageServer;
    private readonly StartupWaitUtility _startupWait;
    private readonly ConcurrentQueue<DiagnosticsWorkItem> _priorityWorkQueue;
    private readonly ConcurrentQueue<DiagnosticsWorkItem> _workQueue;
    private readonly Lazy<IServerWorkDoneManager> _workDoneManager;
    private bool _isDisposed;
    private IDisposable? _configObserverHandle;
    private int _workQueueSize;
    private readonly Lock _workerThreadLock = new Lock();
    private Thread? _diagnosticProcessorThread;
    private bool _isWorkerThreadRunning;
    private DateTime _lastInlineProcess = DateTime.MinValue;

    private readonly ConcurrentDictionary<string, FileDiagnostics> _diagnostics;

    private ConcurrentQueue<FileDiagnostics>? _startupQueue;


    internal IParsingServices Services;
    internal readonly ILogger<DiagnosticsManager> Logger;
    internal GlobalAnalyzers Analyzers;
    internal ISemanticModelProvider ModelProvider;

    public bool AnalyzeUnopenFiles { get; private set; }

    public DiagnosticsManager(
        OpenedFileTracker fileTracker,
        UnturnedAssetFileSyncHandler fileSync,
        LspWorkspaceEnvironment workspaceEnvironment,
        ISemanticModelProvider modelProvider,
        ILanguageServerFacade languageServer,
        IParsingServices parsingServices,
        LanguageServerConfigurationManager configurationManager,
        StartupWaitUtility startupWait,
        ILogger<DiagnosticsManager> logger,
        GlobalAnalyzers analyzers,
        Lazy<IServerWorkDoneManager> workDoneManager)
    {
        _priorityWorkQueue = new ConcurrentQueue<DiagnosticsWorkItem>();
        _workQueue = new ConcurrentQueue<DiagnosticsWorkItem>();
        _diagnostics = new ConcurrentDictionary<string, FileDiagnostics>(OSPathHelper.PathComparer);

        _fileTracker = fileTracker;
        _fileSync = fileSync;
        _workspaceEnvironment = workspaceEnvironment;
        _languageServer = languageServer;

        ModelProvider = modelProvider;
        Services = parsingServices;
        _startupWait = startupWait;
        Logger = logger;
        Analyzers = analyzers;
        _workDoneManager = workDoneManager;

        _fileSync.FileAdded += OnFileOpened;
        _fileSync.FileRemoved += OnFileClosed;
        _fileSync.ContentUpdated += OnContentUpdated;

        _configObserverHandle = configurationManager.Subscribe(this, KnownOptions.AnalyzeUnopenFiles);

        Task.Run(async () =>
        {
            await _startupWait.WaitForStartupAsync();

            try
            {
                OnStartupFinished();
            }
            catch (Exception ex)
            {
                Services.CreateLogger<DiagnosticsManager>().LogError(ex, "Error running OnStartupFinished.");
            }
        });
    }

    void IObserver<IConfigurationSection>.OnCompleted() { }
    void IObserver<IConfigurationSection>.OnError(Exception error) { }
    void IObserver<IConfigurationSection>.OnNext(IConfigurationSection value)
    {
        AnalyzeUnopenFiles = value.GetValue(KnownOptions.AnalyzeUnopenFiles, true);
        if (AnalyzeUnopenFiles)
        {
            lock (_workspaceEnvironment.WorkspaceFoldersLock)
            {
                if (_isDisposed)
                    return;

                _workspaceEnvironment.FileCreated += OnFileCreated;
                _workspaceEnvironment.FileDeleted += OnFileDeleted;
                _workspaceEnvironment.FileUpdated += OnFileUpdated;
                _workspaceEnvironment.FileRenamed += OnFileRenamed;
                _workspaceEnvironment.WorkspaceFolderAdded += OnWorkspaceFolderAdded;
                _workspaceEnvironment.WorkspaceFolderRemoved += OnWorkspaceFolderRemoved;

                foreach (WorkspaceFolderTracker folder in _workspaceEnvironment.WorkspaceFolders.Values)
                {
                    OnWorkspaceFolderAdded(folder);
                }
            }
        }
        else
        {
            List<string> folders;
            lock (_workspaceEnvironment.WorkspaceFoldersLock)
            {
                if (_isDisposed)
                    return;

                _workspaceEnvironment.FileCreated -= OnFileCreated;
                _workspaceEnvironment.FileDeleted -= OnFileDeleted;
                _workspaceEnvironment.FileUpdated -= OnFileUpdated;
                _workspaceEnvironment.FileRenamed -= OnFileRenamed;
                _workspaceEnvironment.WorkspaceFolderAdded -= OnWorkspaceFolderAdded;
                _workspaceEnvironment.WorkspaceFolderRemoved -= OnWorkspaceFolderRemoved;

                _workQueue.Clear();

                if (_diagnostics.IsEmpty)
                    return;

                folders = new List<string>(_workspaceEnvironment.WorkspaceFolders.Count);
                foreach (WorkspaceFolderTracker folder in _workspaceEnvironment.WorkspaceFolders.Values)
                {
                    string filePath = folder.FilePath;

                    if (Path.DirectorySeparatorChar != '/')
                        filePath = filePath.Replace('/', Path.DirectorySeparatorChar);

                    folders.Add(filePath);
                    OnWorkspaceFolderRemoved(folder);
                }
            }

            // requeue any files that are open in the workspace
            (DiagnosticsManager @this, List<string> folders, bool found) state = (this, folders, false);
            _fileSync.ForEachOpenFile(ref state, static (file, ref state) =>
            {
                string filePath = file.File;
                bool needs = false;
                foreach (string folder in state.folders)
                {
                    if (!OSPathHelper.Contains(folder, filePath))
                        continue;

                    needs = true;
                    break;
                }

                if (needs)
                {
                    state.found = true;
                    state.@this.EnqueueWorkItemNoThreadStart(new DiagnosticsWorkItem(filePath, type: DiagnosticsWorkItemType.Recalculate), false);
                }
                return true;
            });
        }
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _configObserverHandle, null)?.Dispose();

        _fileSync.FileAdded -= OnFileOpened;
        _fileSync.FileRemoved -= OnFileClosed;
        _fileSync.ContentUpdated -= OnContentUpdated;

        lock (_workspaceEnvironment.WorkspaceFoldersLock)
        {
            _isDisposed = true;
            if (!AnalyzeUnopenFiles)
                return;

            _workspaceEnvironment.FileCreated -= OnFileCreated;
            _workspaceEnvironment.FileDeleted -= OnFileDeleted;
            _workspaceEnvironment.FileUpdated -= OnFileUpdated;
            _workspaceEnvironment.FileRenamed -= OnFileRenamed;
            _workspaceEnvironment.WorkspaceFolderAdded -= OnWorkspaceFolderAdded;
            _workspaceEnvironment.WorkspaceFolderRemoved -= OnWorkspaceFolderRemoved;
        }
    }

    private void OnStartupFinished()
    {
        ConcurrentQueue<FileDiagnostics>? queue = Interlocked.Exchange(ref _startupQueue, null);
        if (queue != null)
        {
            while (queue.TryDequeue(out FileDiagnostics? diag))
            {
                try
                {
                    diag.Recalculate();
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "Error calculating diagnostics for \"{0}\".", diag.FilePath);
                }
            }
        }

        DiagnosticsManager state = this;
        _fileSync.ForEachOpenFile(ref state, static (file, ref state) =>
        {
            state.GetOrAddFile(file.File, null).Recalculate();
            return true;
        });
    }

    private void OnFileOpened(OpenedFile obj)
    {
        string filePath = obj.File;
        if (Path.DirectorySeparatorChar != '/')
            filePath = filePath.Replace('/', Path.DirectorySeparatorChar);

        if (_diagnostics.TryGetValue(filePath, out FileDiagnostics? file))
        {
            file.SetOpenedFile(obj);
        }
        ReclaculateDiagnostics(filePath);
    }

    private void OnFileClosed(OpenedFile obj)
    {
        string filePath = obj.File;
        if (Path.DirectorySeparatorChar != '/')
            filePath = filePath.Replace('/', Path.DirectorySeparatorChar);

        if (!_diagnostics.TryGetValue(filePath, out FileDiagnostics? file))
            return;

        file.SetOpenedFile(null, obj);
        if (AnalyzeUnopenFiles)
            return;

        file.Clear();
        _diagnostics.Remove(filePath, out _);
    }

    public void PushDiagnostics(FileDiagnostics file, Container<Diagnostic> diagnostics)
    {
        _languageServer.SendNotification(new PublishDiagnosticsParams
        {
            Diagnostics = diagnostics,
            Uri = file.Uri,
            Version = null
        });
    }

    public Diagnostic CreateDiagnostic(in DatDiagnosticMessage msg)
    {
        return new Diagnostic
        {
            Code = new DiagnosticCode(msg.Diagnostic.ErrorId),
            Source = UnturnedDatLanguageServer.DiagnosticSource,
            Message = msg.Message,
            Range = msg.Range.ToRange(),
            Tags = msg.Diagnostic == DatDiagnostics.UNT1018 ? new Container<DiagnosticTag>(DiagnosticTag.Deprecated) : null,
            Severity = (DiagnosticSeverity)msg.Diagnostic.Severity
        };
    }

    public FileDiagnostics GetOrAddFile(string filePath, DocumentUri? uri)
    {
        if (Path.DirectorySeparatorChar != '/')
            filePath = filePath.Replace('/', Path.DirectorySeparatorChar);

        if (_diagnostics.TryGetValue(filePath, out FileDiagnostics? d))
            return d;

        FileDiagnostics newDiagnostics = new FileDiagnostics(filePath, uri ?? DocumentUri.File(filePath), this, Services);
        d = _diagnostics.GetOrAdd(filePath, newDiagnostics);
        if (ReferenceEquals(d, newDiagnostics))
        {
            if (_fileTracker.TryGetFile(newDiagnostics.Uri, out OpenedFile? openedFile))
            {
                newDiagnostics.SetOpenedFile(openedFile, null);
                if (!_fileTracker.TryGetFile(newDiagnostics.Uri, out _))
                    newDiagnostics.SetOpenedFile(null, openedFile);
            }
            else if (Services.Installation.FindFile(filePath, matchLocalizationAlso: true) is { } discoveredFile)
            {
                newDiagnostics.SetDiscoveredFile(discoveredFile);
            }
        }
        else
        {
            (newDiagnostics as IDisposable).Dispose();
        }

        return d;
    }

    private void RemoveDiagnosticsForFiles(string directoryPath)
    {
        foreach (string key in _diagnostics.Keys)
        {
            if (!OSPathHelper.Contains(directoryPath, key))
                continue;

            RemoveDiagnostics(key);
        }
    }

    private void OnContentUpdated(OpenedFile obj)
    {
        int version = obj.ChangeVersion;
        Task.Run(async () =>
        {
            await Task.Delay(500);
            if (version == obj.ChangeVersion)
            {
                EnqueueWorkItem(new DiagnosticsWorkItem(obj.File), isPriority: true);
            }
        });
    }

    private void ReclaculateDiagnostics(string filePath)
    {
        RecalculateOrQueue(GetOrAddFile(filePath, null));
    }

    private void RecalculateOrQueue(FileDiagnostics diagnostics)
    {
        if (_startupWait.HasStartedUp)
        {
            try
            {
                diagnostics.Recalculate();
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Error calculating diagnostics for \"{0}\".", diagnostics.FilePath);
            }
        }
        else
        {
            ConcurrentQueue<FileDiagnostics> queue;
            if (_startupQueue == null)
            {
                ConcurrentQueue<FileDiagnostics>? old = Interlocked.CompareExchange(ref _startupQueue, queue = new ConcurrentQueue<FileDiagnostics>(), null);
                if (old != null)
                    queue = old;
            }
            else
            {
                queue = _startupQueue;
            }

            queue.Enqueue(diagnostics);
        }
    }

    private void TransferDiagnostics(string from, string to)
    {
        if (!_diagnostics.TryRemove(from, out FileDiagnostics? fileDiags))
            return;

        fileDiags.UpdateFileName(to, DocumentUri.File(to));
        _diagnostics[to] = fileDiags;
        RecalculateOrQueue(fileDiags);
    }

    private void RemoveDiagnostics(string filePath)
    {
        if (_diagnostics.TryRemove(filePath, out FileDiagnostics? file))
        {
            file.Clear();
        }
    }

    private void OnWorkspaceFolderAdded(WorkspaceFolderTracker obj)
    {
        string filePath = obj.FilePath;

        if (Path.DirectorySeparatorChar != '/')
            filePath = filePath.Replace('/', Path.DirectorySeparatorChar);

        EnqueueWorkItemNoThreadStart(new DiagnosticsWorkItem(filePath, type: DiagnosticsWorkItemType.DiscoverAll), isPriority: false);
        MaybeStartWorkerThread(forceRunOnWorkerThread: true);
    }

    private void OnWorkspaceFolderRemoved(WorkspaceFolderTracker obj)
    {
        string filePath = obj.FilePath;

        if (Path.DirectorySeparatorChar != '/')
            filePath = filePath.Replace('/', Path.DirectorySeparatorChar);

        EnqueueWorkItemNoThreadStart(new DiagnosticsWorkItem(filePath, type: DiagnosticsWorkItemType.DeleteAll), isPriority: false);
        MaybeStartWorkerThread(forceRunOnWorkerThread: true);
    }

    private void OnFileCreated(WorkspaceFolderTracker tracker, string fullPath)
    {
        EnqueueWorkItem(new DiagnosticsWorkItem(fullPath), isPriority: true);
    }

    private void OnFileDeleted(WorkspaceFolderTracker tracker, string fullPath)
    {
        EnqueueWorkItem(new DiagnosticsWorkItem(fullPath, type: DiagnosticsWorkItemType.Delete), isPriority: true);
    }

    private void OnFileUpdated(WorkspaceFolderTracker tracker, string fullPath)
    {
        EnqueueWorkItem(new DiagnosticsWorkItem(fullPath), isPriority: true);
    }

    private void OnFileRenamed(WorkspaceFolderTracker tracker, string oldFullPath, string newFullPath)
    {
        EnqueueWorkItem(new DiagnosticsWorkItem(newFullPath, oldFullPath), isPriority: true);
    }

    private void EnqueueWorkItemNoThreadStart(DiagnosticsWorkItem workItem, bool isPriority)
    {
        (isPriority ? _priorityWorkQueue : _workQueue).Enqueue(workItem);
        Interlocked.Increment(ref _workQueueSize);
    }

    private void EnqueueWorkItem(DiagnosticsWorkItem workItem, bool isPriority)
    {
        EnqueueWorkItemNoThreadStart(workItem, isPriority);
        MaybeStartWorkerThread();
    }

    private int _queuedMaybeStart;

    private void MaybeStartWorkerThread(bool forceRunOnWorkerThread = false)
    {
        if (!Services.Database.IsInitialized && Interlocked.Exchange(ref _queuedMaybeStart, 1) == 0)
        {
            Services.Database.OnInitialize(_ =>
            {
                MaybeStartWorkerThread(true);
                return Task.CompletedTask;
            });
            return;
        }

        const int maxInlineProcessCt = 3;
        bool exited = false;
        if (!forceRunOnWorkerThread)
        {
            _workerThreadLock.Enter();
            try
            {
                // try to quickly process a small amout of items without spinning up a new thread
                // only spin up a new thread when there are a lot of items added
                if (_priorityWorkQueue.Count + _workQueue.Count <= maxInlineProcessCt && (DateTime.UtcNow - _lastInlineProcess).TotalSeconds > 0.05)
                {
                    _lastInlineProcess = DateTime.UtcNow;
                    _workerThreadLock.Exit();
                    exited = true;

                    int ct = 0;
                    for (; _priorityWorkQueue.Count + ct < maxInlineProcessCt && _priorityWorkQueue.TryDequeue(out DiagnosticsWorkItem workItem); ++ct)
                    {
                        ProcessWorkItem(in workItem, false);
                    }
                    for (; _workQueue.Count + ct < maxInlineProcessCt && _workQueue.TryDequeue(out DiagnosticsWorkItem workItem); ++ct)
                    {
                        ProcessWorkItem(in workItem, false);
                    }

                    _workQueueSize = _priorityWorkQueue.Count + _workQueue.Count;
                }
            }
            finally
            {
                if (!exited)
                    _workerThreadLock.Exit();
            }
        }

        if (_workQueue.IsEmpty && _priorityWorkQueue.IsEmpty)
            return;

        _workerThreadLock.Enter();
        try
        {
            if (_isWorkerThreadRunning)
                return;

            _isWorkerThreadRunning = true;
            _diagnosticProcessorThread = new Thread(WorkerThread);
            _diagnosticProcessorThread.Start();
        }
        finally
        {
            _workerThreadLock.Exit();
        }
    }

    private void WorkerThread()
    {
        IWorkDoneObserver? workDoneObserver = null;
        Task<IWorkDoneObserver>? workDoneObserverTask = null;
        int processed = 0;
        int prevPercentage = 0;
        int prevCount = 0;
        while (_priorityWorkQueue.TryDequeue(out DiagnosticsWorkItem workItem) || _workQueue.TryDequeue(out workItem))
        {
            ++processed;
            if (workDoneObserver == null && workDoneObserverTask == null && _priorityWorkQueue.Count + _workQueue.Count > 16)
            {
                workDoneObserverTask = _workDoneManager.Value.Create(
                    new ProgressToken(Guid.NewGuid().ToString()),
                    new WorkDoneProgressBegin
                    {
                        Title = Properties.Resources.Message_SolvingDiagnostics,
                        Message = Properties.Resources.Message_SolvingDiagnostics_Desc,
                        Percentage = 0,
                        Cancellable = false
                    },
                    onComplete: () => new WorkDoneProgressEnd
                    {
                        Message = Properties.Resources.Message_SolvingDiagnostics_Complete
                    }
                );
            }

            if (workDoneObserver == null && workDoneObserverTask is { IsCompleted: true })
            {
                workDoneObserver = workDoneObserverTask.Result;
                workDoneObserverTask = null;
            }

            if (workDoneObserver != null)
            {
                int percentage = (int)Math.Round(Math.Clamp(processed / (double)Math.Max(0, _workQueueSize), 0, 1) * 100);

                if (percentage != prevPercentage || processed - prevCount > 5)
                {
                    workDoneObserver.OnNext(new WorkDoneProgressReport
                    {
                        Cancellable = false,
                        Percentage = percentage,
                        Message = "(" + processed + " / " + _workQueueSize + ")"
                    });
                    prevPercentage = percentage;
                }
            }

            ProcessWorkItem(in workItem, true);
        }

        if (workDoneObserver != null)
        {
            workDoneObserver.OnCompleted();
            workDoneObserver.Dispose();
        }

        if (workDoneObserverTask != null)
        {
            _ = workDoneObserverTask.ContinueWith(a =>
            {
                a.Result.OnCompleted();
                a.Result.Dispose();
            }, TaskScheduler.Default);
        }

        _workQueueSize = 0;
        _workerThreadLock.Enter();
        _isWorkerThreadRunning = false;
        _workerThreadLock.Exit();

        if (!(_workQueue.IsEmpty && _priorityWorkQueue.IsEmpty) && _diagnosticProcessorThread == null)
        {
            MaybeStartWorkerThread();
        }
    }

    private void ProcessWorkItem(in DiagnosticsWorkItem workItem, bool isInWorkerThread)
    {
        if (workItem.Type == DiagnosticsWorkItemType.DeleteAll)
        {
            RemoveDiagnosticsForFiles(workItem.FilePath);
            return;
        }

        if (workItem.Type == DiagnosticsWorkItemType.Delete)
        {
            RemoveDiagnostics(workItem.FilePath);
            return;
        }

        if (workItem.Type == DiagnosticsWorkItemType.DiscoverAll)
        {
            if (!Directory.Exists(workItem.FilePath))
            {
                RemoveDiagnosticsForFiles(workItem.FilePath);
                return;
            }

            PatternMatchingResult result = UnturnedDatLanguageServer.FileWatcherMatcher.Execute(
                new DirectoryInfoWrapper(new DirectoryInfo(workItem.FilePath))
            );

            if (!result.HasMatches)
            {
                RemoveDiagnosticsForFiles(workItem.FilePath);
                return;
            }

            foreach (FilePatternMatch file in result.Files)
            {
                _workQueue.Enqueue(new DiagnosticsWorkItem(Path.Combine(workItem.FilePath, file.Path)));
                Interlocked.Increment(ref _workQueueSize);
            }

            if (!isInWorkerThread)
                MaybeStartWorkerThread();
            return;
        }

        if (!File.Exists(workItem.FilePath))
        {
            RemoveDiagnostics(workItem.FilePath);
            return;
        }

        if (workItem.RenamedFrom != null)
        {
            TransferDiagnostics(workItem.RenamedFrom, workItem.FilePath);
            return;
        }

        ReclaculateDiagnostics(workItem.FilePath);
    }

    private struct DiagnosticsWorkItem
    {
        public DiagnosticsWorkItemType Type { get; }
        public string FilePath { get; }
        public string? RenamedFrom { get; }

        public DiagnosticsWorkItem(string filePath, string? renamedFrom = null, DiagnosticsWorkItemType type = DiagnosticsWorkItemType.Recalculate)
        {
            Type = type;
            FilePath = filePath;
            RenamedFrom = renamedFrom;
        }
    }

    public enum DiagnosticsWorkItemType
    {
        Recalculate,
        DiscoverAll,
        Delete,
        DeleteAll
    }
}
