using Microsoft.Extensions.Logging;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using UnturnedDat.Data;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.LanguageServer.Completions;
using UnturnedDat.LanguageServer.Files;
using UnturnedDat.LanguageServer.Utility;

namespace UnturnedDat.LanguageServer.Handlers;

internal class KeyCompletionHandler : ICompletionHandler
{
    private readonly ILogger<KeyCompletionHandler> _logger;
    private readonly CompletionRegistrationOptions _completionRegistrationOptions;
    private readonly OpenedFileTracker _fileTracker;
    private readonly IParsingServices _services;
    private ClientCapabilities? _clientCapabilities;

    private readonly StartupWaitUtility _startupWait;

    public KeyCompletionHandler(
        ILogger<KeyCompletionHandler> logger,
        OpenedFileTracker fileTracker,
        IParsingServices services,
        StartupWaitUtility startupWait)
    {
        _logger = logger;
        _fileTracker = fileTracker;
        _services = services;
        _startupWait = startupWait;
        _completionRegistrationOptions = new CompletionRegistrationOptions
        {
            DocumentSelector = UnturnedDatLanguageServer.AssetFileSelector,
            CompletionItem = new CompletionRegistrationCompletionItemOptions
            {
                LabelDetailsSupport = true
            },
            TriggerCharacters = new Container<string>("\"", " "),
            AllCommitCharacters = new Container<string>(" ")
        };
    }

    public async Task<CompletionList> Handle(CompletionParams request, CancellationToken cancellationToken)
    {
        await _startupWait.WaitForStartupAsync();
        cancellationToken.ThrowIfCancellationRequested();

        if (!_fileTracker.TryGetFile(request.TextDocument.Uri, out OpenedFile? file))
        {
            return new CompletionList();
        }

        FilePosition position = request.Position.ToFilePosition();

        _logger.LogInformation("Received completion: {0} @ {1} (FP).", request.TextDocument.Uri, position);

        lock (file.EditLock)
        {
            ISourceFile sourceFile = file.GetSourceFileNoEditLock();

            AssetFileType fileType = AssetFileType.FromFile(sourceFile, _services.Database);

            if (fileType.Information == null)
            {
                fileType = AssetFileType.AssetBaseType(_services.Database);
                if (fileType.Information == null)
                {
                    return new CompletionList();
                }
            }

            // Typing in a value
            // Typing in a key: keywords, enums, candidate assets, etc
            // Typing in a GUID: suggest a random GUID
            // Typing on a new line (in a key)

            DecideKeyCompletionStrategyVisitor visitor = new DecideKeyCompletionStrategyVisitor(position);

            try
            {
                sourceFile.Visit(ref visitor);
            }
            catch (NodeVisitor.BreakException) { }

            BaseCompletionStrategy? strategy = visitor.Strategy;
            if (strategy == null)
            {
                // no completions available
                return new CompletionList();
            }

            _logger.LogInformation("Chose completion type: {0}.", strategy.GetType());

            CompletionStrategyContext strategyContext;
            strategyContext.FileType = fileType;
            strategyContext.Services = _services;
            strategyContext.Position = position;
            strategyContext.File = file;
            strategyContext.Capabilities = _clientCapabilities;
            strategyContext.Context = request.Context;
            strategyContext.PropertyInfo = new Lazy<AutoCompletePropertyInfo>(strategy.CalculatePropertyInfo, LazyThreadSafetyMode.None);

            return strategy.GetCompletions(in strategyContext);
        }
    }

    CompletionRegistrationOptions IRegistration<CompletionRegistrationOptions, CompletionCapability>.GetRegistrationOptions(
        CompletionCapability capability, ClientCapabilities clientCapabilities)
    {
        _clientCapabilities = clientCapabilities;
        return _completionRegistrationOptions;
    }
}