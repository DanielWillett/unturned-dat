using System;
using System.Collections.Generic;
using UnturnedDat.Data.CodeFixes;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Files;

/// <summary>
/// Visits all valid properties in order in an asset file, associating them with their resolved property definitions.
/// </summary>
/// <remarks>Inheriting classes should override <see cref="AcceptResolvedProperty"/>.</remarks>
public abstract class ResolvedPropertyNodeVisitor : OrderedNodeVisitor
{
    private readonly ISemanticModelProvider _modelProvider;
    private readonly IParsingServices _parsingServices;
    private readonly PropertyInclusionFlags _flags;
    private readonly FileRange? _range;
    private readonly HashSet<IPropertySourceNode> _ignoreProperties;

    /// <summary>
    /// Whether or not all properties should be visited, including those who have already been visited in the past through a different node (ex. X, Y, and Z components should all be visited even though they belong to the same property). Defaults to <see langword="false"/>.
    /// </summary>
    public bool VisitDuplicateProperties { get; set; }

    protected override bool IgnoreMetadata => true;

    protected ResolvedPropertyNodeVisitor(
        ISemanticModelProvider modelProvider,
        IParsingServices parsingServices,
        FileRange? range = null,
        PropertyInclusionFlags flags = PropertyInclusionFlags.All | PropertyInclusionFlags.ResolvedOnly)
    {
        _modelProvider = modelProvider;
        _parsingServices = parsingServices;
        _flags = flags;
        _range = range;
        _ignoreProperties = new HashSet<IPropertySourceNode>();
    }

    public static void VisitFile<T>(ISourceFile sourceFile, ref T visitor) where T : ResolvedPropertyNodeVisitor
    {
        if (sourceFile is IAssetSourceFile asset)
        {
            IDictionarySourceNode? assetData = asset.GetAssetDataDictionary(),
                                   metadata = asset.GetMetadataDictionary();
            if (metadata != null || assetData != null)
            {
                metadata?.Visit(ref visitor);
                if (assetData == null)
                {
                    asset.Visit(ref visitor);
                }
                else
                {
                    assetData.Visit(ref visitor);
                    if ((visitor._flags & PropertyInclusionFlags.ResolvedOnly) != 0)
                    {
                        return;
                    }

                    foreach (IPropertySourceNode property in asset.Properties)
                    {
                        if (ReferenceEquals(property, metadata?.Parent) || ReferenceEquals(property, assetData.Parent))
                            continue;

                        visitor.AcceptUnresolvedProperty(property, PropertyBreadcrumbs.Root);
                    }
                }

                return;
            }
        }

        sourceFile.Visit(ref visitor);
    }

    protected virtual void AcceptResolvedProperty(
        DatProperty property,
        IType propertyType,
        ref FileEvaluationContext ctx,
        IPropertySourceNode node) { }

    protected virtual void AcceptUnresolvedProperty(
        IPropertySourceNode node,
        in PropertyBreadcrumbs breadcrumbs) { }

    protected override void AcceptProperty(IPropertySourceNode node)
    {
        if (!node.IsIncluded(_flags))
            return;

        if (_ignoreProperties.Contains(node))
        {
            return;
        }

        if (_range.HasValue)
        {
            FileRange valueRange = node.GetValueRange();
            FileRange keyRange = node.Range;
            FileRange propertyRange = valueRange.End.Character == 0
                ? keyRange
                : new FileRange(keyRange.Start, valueRange.End);

            if (!_range.Value.Overlaps(in propertyRange))
            {
                return;
            }
        }

        if (node is { File: IAssetSourceFile, ValueKind: SourceValueType.Dictionary }
            && ReferenceEquals(node.Parent, node.File)
            && (node.Key.Equals("Asset", StringComparison.OrdinalIgnoreCase) || node.Key.Equals("Metadata", StringComparison.OrdinalIgnoreCase))
            )
        {
            // Metadata { } or Asset { } properties
            return;
        }

        PropertyBreadcrumbs breadcrumbs = PropertyBreadcrumbs.FromNode(node);

        ISourceFile sourceFile = node.File;
        SpecPropertyContext propertyContext = sourceFile.GetPropertyContext();
        // first check file, then if file is localization check asset file
        while (true)
        {
            FileModel model = _modelProvider.GetSemanticModel(sourceFile, propertyContext);
            if (breadcrumbs.IsRoot)
            {
                if (!model.TryGetRootPropertyFromNode(new PropertyNodeSpan(node), out FileModelProperty? info) || info.Property == null || info.Value.Value?.GetValueType() is not { } type)
                {
                    if (propertyContext == SpecPropertyContext.Localization && sourceFile is ILocalizationSourceFile lclSrcFile)
                    {
                        propertyContext = SpecPropertyContext.Property;
                        sourceFile = lclSrcFile.Asset;
                        continue;
                    }

                    if ((_flags & PropertyInclusionFlags.ResolvedOnly) == 0)
                    {
                        AcceptUnresolvedProperty(node, in breadcrumbs);
                    }

                    break;
                }

                if (propertyContext == SpecPropertyContext.Property && node.File != sourceFile)
                {
                    // don't want to double count a localization property that was originally defined in a normal property
                    break;
                }

                if (!VisitDuplicateProperties)
                {
                    if (info.PrimaryPropertyNode.PropertyNode is { } prop)
                        _ignoreProperties.Add(prop);
                    foreach (PropertyNodeSpan span in info.PropertyNodes)
                    {
                        if (span.PropertyNode != null)
                            _ignoreProperties.Add(span.PropertyNode);
                    }
                }

                if ((_flags & PropertyInclusionFlags.UnresolvedOnly) != 0)
                    break;

                FileEvaluationContext ctx = new FileEvaluationContext(_parsingServices, node.File, node.GetRootPosition())
                {
                    RootBreadcrumbs = breadcrumbs
                };

                AcceptResolvedProperty(info.Property, type, ref ctx, node);
            }
            else
            {
                if (!model.TryGetPropertyFromNode(breadcrumbs, new PropertyNodeSpan(node), out FileModelProperty? property) || property.Property == null)
                {
                    if (propertyContext == SpecPropertyContext.Localization && sourceFile is ILocalizationSourceFile lclSrcFile)
                    {
                        propertyContext = SpecPropertyContext.Property;
                        sourceFile = lclSrcFile.Asset;
                        continue;
                    }

                    if ((_flags & PropertyInclusionFlags.ResolvedOnly) == 0)
                    {
                        AcceptUnresolvedProperty(node, in breadcrumbs);
                    }

                    break;
                }

                if (propertyContext == SpecPropertyContext.Property && node.File != sourceFile)
                {
                    // don't want to double count a localization property that was originally defined in a normal property
                    break;
                }

                FileEvaluationContext ctx = new FileEvaluationContext(_parsingServices, node.File, node.GetRootPosition())
                {
                    RootBreadcrumbs = breadcrumbs
                };

                if ((_flags & PropertyInclusionFlags.UnresolvedOnly) != 0)
                    break;

                if (!property.Property.Type.TryEvaluateType(out IType? type, ref ctx))
                    break;

                AcceptResolvedProperty(property.Property, type, ref ctx, node);
            }

            break;
        }
    }
}
