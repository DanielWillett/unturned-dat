#if false
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using UnturnedDat.LanguageServer.Diagnostics;
using UnturnedDat.LanguageServer.Utility;

namespace UnturnedDat.LanguageServer.Handlers;

internal class DocumentDiagnosticHandler : DocumentDiagnosticHandlerBase
{
    private readonly StartupWaitUtility _startupWait;
    private readonly DiagnosticsManager _diagnosticsManager;

    public DocumentDiagnosticHandler(DiagnosticsManager diagnosticsManager, StartupWaitUtility startupWait)
    {
        _diagnosticsManager = diagnosticsManager;
        _startupWait = startupWait;
    }

    /// <inheritdoc />
    protected override DiagnosticsRegistrationOptions CreateRegistrationOptions(
        DiagnosticClientCapabilities capability, ClientCapabilities clientCapabilities)
    {
        return new DiagnosticsRegistrationOptions
        {
            DocumentSelector = UnturnedDatLanguageServer.AssetFileSelector,
            InterFileDependencies = true,
            WorkspaceDiagnostics = false
        };
    }

    /// <inheritdoc />
    public override async Task<RelatedDocumentDiagnosticReport> Handle(DocumentDiagnosticParams request, CancellationToken cancellationToken)
    {
        await _startupWait.WaitForStartupAsync();

        string filePath = Path.GetFullPath(request.TextDocument.Uri.GetFileSystemPath());
        FileDiagnostics diag = _diagnosticsManager.GetOrAddFile(filePath, request.TextDocument.Uri);
        
        Container<Diagnostic> d = diag.GetCurrentDiagnostics();

        return new RelatedFullDocumentDiagnosticReport
        {
            Items = d
        };
    }
}
#endif