using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Collections.Immutable;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Values;
using UnturnedDat.LanguageServer.Files;
using UnturnedDat.LanguageServer.Utility;

namespace UnturnedDat.LanguageServer.Handlers;

internal class InlayHintsHandler : IInlayHintsHandler
{
    private readonly IParsingServices _parsingServices;
    private readonly ISemanticModelProvider _modelProvider;
    private readonly OpenedFileTracker _fileTracker;
    private readonly StartupWaitUtility _startupWait;

    public InlayHintsHandler(
        IParsingServices parsingServices,
        ISemanticModelProvider modelProvider,
        OpenedFileTracker fileTracker,
        StartupWaitUtility startupWait)
    {
        _parsingServices = parsingServices;
        _modelProvider = modelProvider;
        _fileTracker = fileTracker;
        _startupWait = startupWait;
    }

    internal static InlayHint CreateHint(ISourceFile sourceFile, InlayHintMetadata metadata, FileModelValue value)
    {
        FilePosition position = metadata.Position.IsInvalid ? GetDefaultPosition(sourceFile, value) : metadata.Position;
        return new InlayHint
        {
            Label = new StringOrInlayHintLabelParts(metadata.Text),
            Position = position.IsInvalid ? null! : position.ToPosition(),
            PaddingLeft = true,
            PaddingRight = true,
            Tooltip = metadata.MarkdownDescription != null
                          ? new StringOrMarkupContent(
                                new MarkupContent { Value = metadata.MarkdownDescription, Kind = MarkupKind.Markdown }
                            )
                          : metadata.Description != null ? new StringOrMarkupContent(metadata.Description) : null
        };
    }

    private static FilePosition GetDefaultPosition(ISourceFile sourceFile, FileModelValue value)
    {
        IPropertySourceNode? propertyNode = value.GetParentNode() as IPropertySourceNode;
        propertyNode ??= value.ValueNode?.Parent as IPropertySourceNode;
        
        if (propertyNode != null)
        {
            FileRange range = propertyNode.Range;
            OpenedFile file = (OpenedFile)sourceFile.WorkspaceFile;
            int lineLen = file.GetLineLength(range.End.Line);
            return new FilePosition(range.End.Line, lineLen + 1);
        }

        if (value.ValueNode != null)
        {
            FilePosition pos = value.ValueNode.Range.End;
            return new FilePosition(pos.Line, pos.Character + 1);
        }

        return default;
    }

    public async Task<InlayHintContainer?> Handle(InlayHintParams request, CancellationToken cancellationToken)
    {
        await _startupWait.WaitForStartupAsync();

        cancellationToken.ThrowIfCancellationRequested();

        if (!_fileTracker.TryGetFile(request.TextDocument.Uri, out OpenedFile? file))
        {
            return new InlayHintContainer();
        }

        ISourceFile sourceFile = file.SourceFile;

        FileModel model = _modelProvider.GetSemanticModel(sourceFile);
        List<InlayHint> hints = new List<InlayHint>(4);

        FileEvaluationContext ctx = new FileEvaluationContext(_parsingServices, sourceFile);

        BuildHints(model, hints, ref ctx);

        return new InlayHintContainer(hints);
    }

    InlayHintRegistrationOptions IRegistration<InlayHintRegistrationOptions, InlayHintClientCapabilities>.GetRegistrationOptions(
        InlayHintClientCapabilities capability, ClientCapabilities clientCapabilities)
    {
        return new InlayHintRegistrationOptions
        {
            DocumentSelector = UnturnedDatLanguageServer.AssetFileSelector,
            ResolveProvider = false,
            WorkDoneProgress = false
        };
    }

    private static void BuildHints(IFileModelWithProperties model, List<InlayHint> hints, ref FileEvaluationContext ctx)
    {
        ImmutableArray<FileModelProperty?> props = model.Properties;
        if (props.IsDefaultOrEmpty)
            return;

        foreach (FileModelProperty? prop in props)
        {
            if (prop == null)
                continue;

            BuildHintsForValue(prop.Value, hints, ref ctx);
        }
    }

    private static void BuildHintsForValue(FileModelValue value, List<InlayHint> hints, ref FileEvaluationContext ctx)
    {
        if (value.Value == null)
            return;

        InlayHintVisitor v;
        v.Hint = null;

        // todo
        ctx.RootBreadcrumbs = value.ValueNode != null ? PropertyBreadcrumbs.FromNode(value.ValueNode) : PropertyBreadcrumbs.Root;
        
        if (value.Value.TryVisitMetadataUnsafe(ref v, value.ValueNode, ref ctx, ValueMetadataIncludes.InlayHint, out bool isPopulated)
            && isPopulated)
        {
            if (v.Hint != null)
            {
                InlayHint hint = CreateHint(ctx.File, v.Hint, value);
                if (hint.Position != null)
                    hints.Add(hint);
            }

            return;
        }

        switch (value)
        {
            case IFileModelWithProperties propModel:
                BuildHints(propModel, hints, ref ctx);
                break;

            case FileModelListValue listValue:
                foreach (FileModelListElement elem in listValue.Elements)
                {
                    BuildHintsForValue(elem.Value, hints, ref ctx);
                }

                break;
        }
    }

    private struct InlayHintVisitor : IValueMetadataVisitor
    {
        public InlayHintMetadata? Hint;

        public void Accept<T>(ValueMetadata<T> metadata, bool metadataIsPopulated) where T : IEquatable<T>
        {
            Hint = metadata.InlayHint;
        }
    }
}