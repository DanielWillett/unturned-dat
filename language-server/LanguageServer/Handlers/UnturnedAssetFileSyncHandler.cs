using MediatR;
using Microsoft.Extensions.Logging;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.Capabilities;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project;
using UnturnedDat.LanguageServer.Files;
using UnturnedDat.LanguageServer.Protocol;

namespace UnturnedDat.LanguageServer.Handlers;

internal class UnturnedAssetFileSyncHandler : ITextDocumentSyncHandler
{
    private readonly OpenedFileTracker _fileTracker;
    private readonly ILanguageServerFacade _langServer;
    private readonly ILogger<UnturnedAssetFileSyncHandler> _logger;
    private readonly Lazy<IParsingServices> _parsingServices;

    private readonly TextDocumentChangeRegistrationOptions _changeRegistrationOptions;
    private readonly TextDocumentOpenRegistrationOptions _openRegistrationOptions;
    private readonly TextDocumentCloseRegistrationOptions _closeRegistrationOptions;
    private readonly TextDocumentSaveRegistrationOptions _saveRegistrationOptions;

    public event Action<OpenedFile>? ContentUpdated;
    public event Action<OpenedFile>? FileAdded;
    public event Action<OpenedFile>? FileRemoved;

    public UnturnedAssetFileSyncHandler(
        OpenedFileTracker fileTracker,
        ILanguageServerFacade langServer,
        ILogger<UnturnedAssetFileSyncHandler> logger,
        Lazy<IParsingServices> parsingServices)
    {
        const TextDocumentSyncKind syncKind = TextDocumentSyncKind.Incremental;

        _fileTracker = fileTracker;
        _langServer = langServer;
        _logger = logger;
        _parsingServices = parsingServices;
        _changeRegistrationOptions = new TextDocumentChangeRegistrationOptions
        {
            DocumentSelector = UnturnedDatLanguageServer.AssetFileSelector,
            SyncKind = syncKind
        };
        _openRegistrationOptions = new TextDocumentOpenRegistrationOptions
        {
            DocumentSelector = UnturnedDatLanguageServer.AssetFileSelector
        };
        _closeRegistrationOptions = new TextDocumentCloseRegistrationOptions
        {
            DocumentSelector = UnturnedDatLanguageServer.AssetFileSelector
        };
        _saveRegistrationOptions = new TextDocumentSaveRegistrationOptions
        {
            DocumentSelector = UnturnedDatLanguageServer.AssetFileSelector,
            IncludeText = true // todo: do i need this?
        };
    }

    /// <inheritdoc />
    TextDocumentChangeRegistrationOptions IRegistration<TextDocumentChangeRegistrationOptions, TextSynchronizationCapability>.GetRegistrationOptions(
        TextSynchronizationCapability capability, ClientCapabilities clientCapabilities)
    {
        return _changeRegistrationOptions;
    }

    /// <inheritdoc />
    TextDocumentOpenRegistrationOptions IRegistration<TextDocumentOpenRegistrationOptions, TextSynchronizationCapability>.GetRegistrationOptions(
        TextSynchronizationCapability capability, ClientCapabilities clientCapabilities)
    {
        return _openRegistrationOptions;
    }

    /// <inheritdoc />
    TextDocumentCloseRegistrationOptions IRegistration<TextDocumentCloseRegistrationOptions, TextSynchronizationCapability>.GetRegistrationOptions(
        TextSynchronizationCapability capability, ClientCapabilities clientCapabilities)
    {
        return _closeRegistrationOptions;
    }

    /// <inheritdoc />
    TextDocumentSaveRegistrationOptions IRegistration<TextDocumentSaveRegistrationOptions, TextSynchronizationCapability>.GetRegistrationOptions(
        TextSynchronizationCapability capability, ClientCapabilities clientCapabilities)
    {
        return _saveRegistrationOptions;
    }

    /// <inheritdoc />
    public TextDocumentAttributes GetTextDocumentAttributes(DocumentUri uri)
    {
        return new TextDocumentAttributes(uri, UnturnedDatLanguageServer.LanguageId);
    }

    /// <inheritdoc />
    public Task<Unit> Handle(DidOpenTextDocumentParams request, CancellationToken cancellationToken)
    {
        //_logger.LogInformation("Received didOpenTextDocument: {0}", request.TextDocument.Uri);
        OpenedFile file = _fileTracker.GetOrAddFile(request.TextDocument.Uri, request.TextDocument.Version, request.TextDocument.Text, out _);

        file.RecalculateTypeInfo();

        FileAdded?.Invoke(file);
        return Unit.Task;
    }

    /// <inheritdoc />
    public Task<Unit> Handle(DidChangeTextDocumentParams request, CancellationToken cancellationToken)
    {
        //_logger.LogInformation("Received didChangeTextDocument: {0}", request.TextDocument.Uri);

        if (!_fileTracker.TryGetFile(request.TextDocument.Uri, out OpenedFile? file))
            return Unit.Task;

        try
        {
            file.UpdateText(request, (file, request) =>
            {
                foreach (TextDocumentContentChangeEvent change in request.ContentChanges)
                {
                    if (change.Range == null)
                    {
                        file.SetFullText(change.Text);
                        continue;
                    }

                    if (string.IsNullOrEmpty(change.Text))
                    {
                        file.RemoveText(change.Range.ToFileRange());
                    }
                    else if (change.Range.IsEmpty())
                    {
                        file.InsertText(change.Range.Start.ToFilePosition(), change.Text);
                    }
                    else
                    {
                        file.ReplaceText(change.Range.ToFileRange(), change.Text);
                    }
                }
            });

            file.Version = request.TextDocument.Version;
#if DEBUG
            file.AssertFileHasValidIndex();
#endif
        }
        catch
        {
            if (file.IsFaulted)
                RequestFileContent(file.Uri);
            throw;
        }

        ContentUpdated?.Invoke(file);
        return Unit.Task;
    }

    private void RequestFileContent(DocumentUri document)
    {
        Task.Run(async () =>
        {
            _logger.LogWarning("Had to request file content for {0}.", document.GetFileSystemPath());
            GetDocumentContentResponse response = await _langServer.General.SendRequest(new GetDocumentContentParams
            {
                Document = document
            }, CancellationToken.None);

            if (response.Text == null)
            {
                _logger.LogError("File not found or couldn't be read.");
            }

            if (_fileTracker.TryGetFile(document, out OpenedFile? file))
            {
                file.SetFullText(response.Text);
                file.Version = response.Version;
                ContentUpdated?.Invoke(file);
                _logger.LogWarning("File text updated.");
            }
            else
            {
                _logger.LogError("File already closed.");
            }
        });
    }

    /// <inheritdoc />
    public Task<Unit> Handle(DidCloseTextDocumentParams request, CancellationToken cancellationToken)
    {
        //_logger.LogInformation("Received didCloseTextDocument: {0}", request.TextDocument.Uri);
        if (_fileTracker.TryRemoveFile(request.TextDocument.Uri, out OpenedFile? file))
        {
            InvokeFileRemoved(file);
        }
        return Unit.Task;
    }

    /// <inheritdoc />
    public Task<Unit> Handle(DidSaveTextDocumentParams request, CancellationToken cancellationToken)
    {
        if (request.Text == null)
            return Unit.Task;

        //_logger.LogInformation("Received didSaveTextDocument: {0}", request.TextDocument.Uri);

        int? version = request.TextDocument switch
        {
            OptionalVersionedTextDocumentIdentifier o => o.Version,
            VersionedTextDocumentIdentifier v => v.Version,
            _ => null
        };

        OpenedFile file = _fileTracker.GetOrAddFile(request.TextDocument.Uri, version, request.Text, out bool added);
        
        if (added)
            FileAdded?.Invoke(file);
        else
            ContentUpdated?.Invoke(file);
        return Unit.Task;
    }

    private void InvokeFileRemoved(OpenedFile file)
    {
        if (_parsingServices.Value.Workspace is INotifyWhenClosedWorkspaceEnvironment ws)
        {
            ws.NotifyFileClosed(file);
        }

        FileRemoved?.Invoke(file);
    }

    public int ForEachOpenFile<TState>(ref TState state, ForEachFileWhileHandle<TState> action)
    {
        return _fileTracker.ForEachOpenFile(ref state, action);
    }
}
