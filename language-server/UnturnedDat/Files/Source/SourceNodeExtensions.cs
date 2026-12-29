using System;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using UnturnedDat.Data.CodeFixes;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Files;

public static class SourceNodeExtensions
{
    extension(IDictionarySourceNode node)
    {
        /// <summary>
        /// Whether or not this node is the root dictionary in the file.
        /// </summary>
        public bool IsRootNode => ReferenceEquals(node.Parent, node);

        /// <summary>
        /// Try to get a property's value by name.
        /// </summary>
        public bool TryGetPropertyValue(string propertyName, [NotNullWhen(true)] out IAnyValueSourceNode? value)
        {
            if (!node.TryGetProperty(propertyName, out IPropertySourceNode? property) || !property.HasValue)
            {
                value = null;
                return false;
            }

            value = property.Value;
            return value != null;
        }

        /// <summary>
        /// Try to get a property's string value by name.
        /// </summary>
        public bool TryGetPropertyValue(string propertyName, [NotNullWhen(true)] out IValueSourceNode? value)
        {
            return node.TryGetPropertyValue(propertyName, out IAnyValueSourceNode? anyValue) & ((value = anyValue as IValueSourceNode) != null);
        }

        /// <summary>
        /// Try to get a property's dictionary value by name.
        /// </summary>
        public bool TryGetPropertyValue(string propertyName, [NotNullWhen(true)] out IDictionarySourceNode? value)
        {
            return node.TryGetPropertyValue(propertyName, out IAnyValueSourceNode? anyValue) & ((value = anyValue as IDictionarySourceNode) != null);
        }

        /// <summary>
        /// Try to get a property's list value by name.
        /// </summary>
        public bool TryGetPropertyValue(string propertyName, [NotNullWhen(true)] out IListSourceNode? value)
        {
            return node.TryGetPropertyValue(propertyName, out IAnyValueSourceNode? anyValue) & ((value = anyValue as IListSourceNode) != null);
        }

        /// <summary>
        /// Try to get a property by it's key or alias.
        /// </summary>
        public bool TryGetProperty(DatProperty property, ref FileEvaluationContext ctx, [NotNullWhen(true)] out IPropertySourceNode? propertyNode, LegacyExpansionFilter filter = LegacyExpansionFilter.Either, string? baseKey = null)
        {
            if (ctx.CachedProperty == property && ctx.CachedPropertyNode != null)
            {
                propertyNode = ctx.CachedPropertyNode;
                return true;
            }

            
            if (property.Keys.IsDefaultOrEmpty)
            {
                if (node.TryGetProperty(CombineKeys(baseKey, property.Key), out propertyNode))
                    return true;
            }
            else
            {
                foreach (DatPropertyKey key in property.Keys)
                {
                    if (!key.IsValidCandidate(ref ctx))
                        continue;

                    if (node.TryGetProperty(CombineKeys(baseKey, key.Key), out propertyNode))
                        return true;
                }
            }

            propertyNode = null;
            return false;
        }

        /// <summary>
        /// Gets a property of this asset from the root level of the asset data. This properly handles 'Metadata' properties. Updates the <see cref="FileEvaluationContext.RootPosition"/> property as needed.
        /// </summary>
        /// <remarks>Also will look for localization properties in the corresponding localization files, and vice versa with asset properties.</remarks>
        public bool TryResolveProperty(DatProperty property, ref FileEvaluationContext ctx, [NotNullWhen(true)] out IPropertySourceNode? propertyNode, LegacyExpansionFilter context = LegacyExpansionFilter.Either)
        {
            if (node is ILocalizationSourceFile local && property.Context != SpecPropertyContext.Localization)
                node = local.Asset;

            if (node is not IAssetSourceFile asset)
            {
                ctx.RootPosition = AssetDatPropertyPosition.Root;
                return node.TryGetProperty(property, ref ctx, out propertyNode, context);
            }

            if (property.Context == SpecPropertyContext.Localization)
            {
                ctx.RootPosition = AssetDatPropertyPosition.Root;
                foreach (ILocalizationSourceFile localFile in asset.Localization)
                {
                    if (localFile.TryResolveProperty(property, ref ctx, out propertyNode, context))
                        return true;
                }

                propertyNode = null;
                return false;
            }

            IDictionarySourceNode? assetData = asset.GetAssetDataDictionary();
            IDictionarySourceNode? metadata = asset.GetMetadataDictionary();
            switch (property.AssetPosition)
            {
                default:
                    if (assetData != null)
                    {
                        ctx.RootPosition = AssetDatPropertyPosition.Asset;
                        return assetData.TryGetProperty(property, ref ctx, out propertyNode, context);
                    }

                    ctx.RootPosition = AssetDatPropertyPosition.Root;
                    return asset.TryGetProperty(property, ref ctx, out propertyNode, context);

                case AssetDatPropertyPositionExpectation.MetadataOnlyIfExistsOtherwiseRoot:
                    if (metadata != null)
                    {
                        ctx.RootPosition = AssetDatPropertyPosition.Metadata;
                        return metadata.TryGetProperty(property, ref ctx, out propertyNode, context);
                    }

                    ctx.RootPosition = AssetDatPropertyPosition.Root;
                    return asset.TryGetProperty(property, ref ctx, out propertyNode, context);
                
                case AssetDatPropertyPositionExpectation.MetadataOnlyIfExistsOtherwiseAssetData:
                    if (metadata != null)
                    {
                        ctx.RootPosition = AssetDatPropertyPosition.Metadata;
                        return metadata.TryGetProperty(property, ref ctx, out propertyNode, context);
                    }

                    goto default;

                case AssetDatPropertyPositionExpectation.MetadataOrAssetData:
                    if (metadata != null)
                    {
                        ctx.RootPosition = AssetDatPropertyPosition.Metadata;
                        if (metadata.TryGetProperty(property, ref ctx, out propertyNode, context))
                            return true;
                    }

                    goto default;

                case AssetDatPropertyPositionExpectation.Root:
                    ctx.RootPosition = AssetDatPropertyPosition.Root;
                    return asset.TryGetProperty(property, ref ctx, out propertyNode, context);

                case AssetDatPropertyPositionExpectation.Asset:
                    if (assetData != null)
                    {
                        ctx.RootPosition = AssetDatPropertyPosition.Asset;
                        return assetData.TryGetProperty(property, ref ctx, out propertyNode, context);
                    }

                    propertyNode = null;
                    return false;

                case AssetDatPropertyPositionExpectation.Metadata:
                    if (metadata != null)
                    {
                        ctx.RootPosition = AssetDatPropertyPosition.Metadata;
                        return metadata.TryGetProperty(property, ref ctx, out propertyNode, context);
                    }

                    propertyNode = null;
                    return false;
            }
        }
    }

    extension(IPropertySourceNode property)
    {
        /// <summary>
        /// Checks if a property should be included given a set of <see cref="PropertyInclusionFlags"/>.
        /// </summary>
        public bool IsIncluded(PropertyInclusionFlags inclusionFlags)
        {
            if ((inclusionFlags & PropertyInclusionFlags.All) == PropertyInclusionFlags.All)
                return true;

            RootDictionaryPosition pos = property.GetRootAssetNode(out _);
            return pos switch
            {
                RootDictionaryPosition.Metadata => (inclusionFlags & PropertyInclusionFlags.Metadata) != 0,
                RootDictionaryPosition.Asset or RootDictionaryPosition.Root => (inclusionFlags & PropertyInclusionFlags.AssetOrRoot) != 0,
                _ => (inclusionFlags & PropertyInclusionFlags.NonRootProperties) != 0
            };
        }

        /// <summary>
        /// Gets the range of this property including the key and value if it exists.
        /// </summary>
        public FileRange GetFullRange()
        {
            FileRange r = property.Range;
            if (!property.HasValue)
                return r;

            FileRange valueRange = property.GetValueRange();
            if (valueRange.Start.Line >= r.Start.Line)
            {
                r.Encapsulate(valueRange);
            }

            return r;
        }
    }

    extension(IParentSourceNode property)
    {
        /// <summary>
        /// Gets which root dictionary this property is in, including sub-properties.
        /// </summary>
        public AssetDatPropertyPosition GetRootPosition()
        {
            if (property.File is not IAssetSourceFile)
                return AssetDatPropertyPosition.Root;

            for (IParentSourceNode node = property;; node = node.Parent)
            {
                if (node == node.File)
                {
                    return AssetDatPropertyPosition.Root;
                }

                // Root > "Asset" > { }
                if (node.Parent is not IPropertySourceNode propertyNode || propertyNode.Parent != propertyNode.File)
                    continue;

                if (propertyNode.Key.Equals("Asset", StringComparison.OrdinalIgnoreCase))
                {
                    return AssetDatPropertyPosition.Asset;
                }

                if (propertyNode.Key.Equals("Metadata", StringComparison.OrdinalIgnoreCase))
                {
                    return AssetDatPropertyPosition.Metadata;
                }
            }
        }
    }

    extension(IAssetSourceFile root)
    {
        /// <summary>
        /// Either the data in the 'Asset' dictionary, or the root dictionary if not present.
        /// </summary>
        public IDictionarySourceNode AssetData => root.GetAssetDataDictionary() ?? root;

        /// <summary>
        /// The data in the 'Metadata' dictionary.
        /// </summary>
        public IDictionarySourceNode? GetMetadataDictionary()
        {
            if (!root.TryGetProperty("Metadata", out IPropertySourceNode? property))
            {
                return null;
            }

            return property.Value as IDictionarySourceNode;
        }

        /// <summary>
        /// The data in the 'Asset' dictionary.
        /// </summary>
        public IDictionarySourceNode? GetAssetDataDictionary()
        {
            if (!root.TryGetProperty("Asset", out IPropertySourceNode? property))
            {
                return null;
            }

            return property.Value as IDictionarySourceNode;
        }

        /// <summary>
        /// Attempts to add localization to the node later on. Used with the 
        /// </summary>
        public bool TryAddLocalization(ImmutableArray<ILocalizationSourceFile> localization, [NotNullWhen(true)] out IAssetSourceFile? sourceFile)
        {
            if (root is not RootAssetNodeSkippedLocalization rootAssetNode)
            {
                sourceFile = null;
                return false;
            }

            sourceFile = rootAssetNode.CreateWithLocalization(localization);
            return true;
        }
    }

    extension(ISourceNode root)
    {
        public IParentSourceNode? ParentOrNull
        {
            get
            {
                IParentSourceNode parent = root.Parent;
                if ((object)parent == root)
                    return null;

                return parent;
            }
        }

        /// <summary>
        /// Determines whether this node is the root node, the Assets dictionary node, or the Metadata dictionary node.
        /// </summary>
        /// <param name="rootDictionary">The dictionary where this node exists, or <see langword="null"/> if 'Other' is returned.</param>
        /// <returns>The position, or 'Other' if it's not a recognized node.</returns>
        public RootDictionaryPosition GetRootAssetNode(out IDictionarySourceNode? rootDictionary)
        {
            // todo: revisit
            IPropertySourceNode? prop;

            switch (root)
            {
                case ISourceFile assetSrc:
                    rootDictionary = assetSrc;
                    return RootDictionaryPosition.Root;

                case IPropertySourceNode property:
                    prop = property;
                    rootDictionary = property.Value as IDictionarySourceNode;
                    break;

                case IDictionarySourceNode { Parent: IPropertySourceNode dictProperty } dict:
                    prop = dictProperty;
                    rootDictionary = dict;
                    break;

                default:
                    rootDictionary = null;
                    return RootDictionaryPosition.Other;
            }

            if (root.File is IAssetSourceFile)
            {
                if (string.Equals(prop.Key, "Asset", StringComparison.OrdinalIgnoreCase))
                {
                    return rootDictionary == null ? RootDictionaryPosition.Other : RootDictionaryPosition.Asset;
                }

                if (string.Equals(prop.Key, "Metadata", StringComparison.OrdinalIgnoreCase))
                {
                    return rootDictionary == null ? RootDictionaryPosition.Other : RootDictionaryPosition.Metadata;
                }
            }

            rootDictionary = null;
            return RootDictionaryPosition.Other;
        }

        /// <summary>
        /// Gets the type of properties that are present in this node's file.
        /// </summary>
        /// <returns>Either <see cref="SpecPropertyContext.Property"/> or <see cref="SpecPropertyContext.Localization"/>.</returns>
        public SpecPropertyContext GetPropertyContext()
        {
            return root.File switch
            {
                ILocalizationSourceFile => SpecPropertyContext.Localization,
                _                       => SpecPropertyContext.Property
            };
        }
    }

    extension(IAnyChildrenSourceNode root)
    {
        /// <summary>
        /// Gets the best node overlapping the given index.
        /// </summary>
        public ISourceNode? GetNodeFromIndex(int characterIndex, bool ignoreMetadata = true)
        {
            GetNodeFromIndexVisitor visitor = new GetNodeFromIndexVisitor(characterIndex, ignoreMetadata);
            CancellationTokenSource src = new CancellationTokenSource();
            visitor.Token = src.Token;
            try
            {
                root.Visit(ref visitor);
            }
            catch (NodeVisitor.BreakException)
            {
                return visitor.BestMatch;
            }
            finally
            {
                src.Dispose();
            }

            return null;
        }

        /// <summary>
        /// Gets the best node overlapping the given position.
        /// </summary>
        public ISourceNode? GetNodeFromPosition(FilePosition position, bool ignoreMetadata = true)
        {
            GetNodeFromPositionVisitor visitor = new GetNodeFromPositionVisitor(position, ignoreMetadata);
            CancellationTokenSource src = new CancellationTokenSource();
            visitor.Token = src.Token;
            try
            {
                root.Visit(ref visitor);
            }
            catch (NodeVisitor.BreakException) { }
            finally
            {
                src.Dispose();
            }

            return visitor.BestMatch;
        }
    }

    internal static bool FilterMatches(LegacyExpansionFilter filter, PropertyResolutionContext context)
    {
        return context switch
        {
            PropertyResolutionContext.Legacy => filter != LegacyExpansionFilter.Modern,
            _ => filter != LegacyExpansionFilter.Legacy
        };
    }

    internal static bool FilterMatches(LegacyExpansionFilter filter, LegacyExpansionFilter context)
    {
        return filter == LegacyExpansionFilter.Either
               || context == LegacyExpansionFilter.Either
               || filter == context;
    }

    internal static string CombineKeys(string? a, string? b)
    {
        if (string.IsNullOrEmpty(b))
        {
            if (string.IsNullOrEmpty(a))
                return string.Empty;

            if (a[^1] == '_')
                return a[..^1];

            return a;
        }

        if (string.IsNullOrEmpty(a))
            return b;

        if (a[^1] == '_')
            return a + b;

        return a + "_" + b;
    }

    private class GetNodeFromIndexVisitor(int index, bool ignoreMetadata) : OrderedNodeVisitor
    {
        internal ISourceNode? BestMatch;

        protected override bool IgnoreMetadata => ignoreMetadata;

        protected override void AcceptNode(ISourceNode node)
        {
            if (node.FirstCharacterIndex >= index && node.LastCharacterIndex <= index + 1)
            {
                if (BestMatch == null || BestMatch.FirstCharacterIndex <= node.FirstCharacterIndex)
                    BestMatch = node;
                return;
            }

            if (BestMatch != null)
            {
                throw new BreakException();
            }
        }
    }

    private class GetNodeFromPositionVisitor(FilePosition position, bool ignoreMetadata) : OrderedNodeVisitor
    {
        internal ISourceNode? BestMatch;

        protected override bool IgnoreMetadata => ignoreMetadata;

        protected override void AcceptNode(ISourceNode node)
        {
            if (node.Range.Contains(position) || (node.Range.End.Line == position.Line && position.Character == node.Range.End.Character + 1))
            {
                if (BestMatch == null || BestMatch.FirstCharacterIndex <= node.FirstCharacterIndex)
                    BestMatch = node;
                return;
            }

            if (BestMatch != null && BestMatch.Range.End.Line < node.Range.Start.Line)
            {
                throw new BreakException();
            }
        }
    }
}

public enum RootDictionaryPosition
{
    Root,
    Asset,
    Metadata,
    Other
}