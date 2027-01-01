using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using UnturnedDat.Data;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;

namespace UnturnedDat.LanguageServer.Files;

internal class FileEvaluationContextFactory
{
    private readonly OpenedFileTracker _fileTracker;
    private readonly IParsingServices _services;

    public FileEvaluationContextFactory(
        OpenedFileTracker fileTracker,
        IParsingServices services)
    {
        _fileTracker = fileTracker;
        _services = services;
    }

    public bool TryCreate(
        Position position,
        DocumentUri uri,
        [UnscopedRef] out FileEvaluationContext ctx,
        [NotNullWhen(true)] out DatProperty? property,
        out PropertyNodeSpan propertyNode,
        [NotNullWhen(true)] out ISourceNode? node,
        [NotNullWhen(true)] out OpenedFile? file,
        [NotNullWhen(true)] out FileModelValue? value
    )
    {
        node = null;
        if (!_fileTracker.TryGetFile(uri, out file))
        {
            Unsafe.SkipInit(out ctx);
            property = null;
            propertyNode = default;
            value = null;
            return false;
        }

        ISourceFile sourceFile = file.SourceFile;

        FilePosition filePos = position.ToFilePosition();
        node = sourceFile.GetNodeFromPosition(filePos);
        GetRelationalNodes(node, out IAnyValueSourceNode? valueNode, out IPropertySourceNode? parentNode);

        PropertyNodeSpan nodeSpan = PropertyNodeSpan.FullOrDefault(parentNode);
        if (parentNode != null && (object?)node == parentNode)
        {
            int startIndex = parentNode.FirstCharacterIndex + (parentNode.KeyIsQuoted ? 1 : 0);
            int endIndex = parentNode.LastCharacterIndex - (parentNode.KeyIsQuoted ? 2 : 0);
            int relativeIndex = file.GetIndex(filePos) - startIndex;
            if (relativeIndex >= 0 && relativeIndex <= endIndex)
            {
                try
                {
                    nodeSpan = PropertyNodeSpan.Caret(parentNode, relativeIndex);
                }
                catch (ArgumentException)
                {
                    // ignored (highlighting outside the property)
                }
            }
        }

        propertyNode = nodeSpan;
        if (parentNode == null)
        {
            ctx = new FileEvaluationContext(
                _services,
                sourceFile
            );
            property = null;
            value = null;
            return false;
        }

        ctx = new FileEvaluationContext(
            _services,
            sourceFile,
            parentNode.GetRootPosition()
        );

        PropertyBreadcrumbs breadcrumbs;
        if (valueNode?.Parent is IListSourceNode)
        {
            for (; valueNode.Parent is IAnyValueSourceNode v; valueNode = v) ;
            breadcrumbs = PropertyBreadcrumbs.FromNode(valueNode.Parent);
        }
        else
            breadcrumbs = PropertyBreadcrumbs.FromNode(valueNode?.Parent ?? parentNode);

        ctx.RootBreadcrumbs = breadcrumbs;

        FileModel model = ctx.GetSemanticModel();

        if (model.TryGetPropertyFromNode(breadcrumbs, propertyNode, out FileModelProperty? propertyModel))
        {
            if (!propertyModel.TryFindSpan(propertyNode.PropertyNode!, out propertyNode))
            {
                propertyNode = new PropertyNodeSpan(parentNode);
            }

            property = propertyModel.Property;
            value = propertyModel.Value;
            return property != null;
        }
        
        // special case for Asset/Metadata dictionaries
        if (sourceFile is IAssetSourceFile
            && parentNode.Parent == sourceFile
            && (parentNode.Key.Equals("Asset", StringComparison.OrdinalIgnoreCase)
                || parentNode.Key.Equals("Metadata", StringComparison.OrdinalIgnoreCase)
            )
            && ctx.Services.Database.TryFindType(QualifiedType.AssetBaseType, out DatType? type)
            && type is DatFileType assetFileType
        )
        {
            foreach (DatProperty prop in assetFileType.Properties)
            {
                if (prop.Type is not NullType || !string.Equals(prop.Key, parentNode.Key, StringComparison.OrdinalIgnoreCase))
                    continue;

                property = prop;
                value = null;
                node = parentNode;
                propertyNode = new PropertyNodeSpan(parentNode);
                value = null;
                return false;
            }
        }

        property = null;
        value = null;
        return false;
    }

    internal static void GetRelationalNodes(ISourceNode? node, out IAnyValueSourceNode? valueNode, out IPropertySourceNode? propertyNode)
    {
        if (node == null)
        {
            propertyNode = null;
            valueNode = null;
        }
        else
        {
            ValueNodeDescriptor desc = ValueNodeDescriptor.FromNode(node);
            valueNode = desc.Value;
            propertyNode = desc.Property ?? desc.ListProperty;
        }
    }
}