using System;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Files;

public struct FileEvaluationContext
{
    internal static FileEvaluationContext None = default;

    private AssetDatPropertyPosition _rootPosition;
    private PropertyBreadcrumbs _rootBreadcrumbs;
    private IDictionarySourceNode? _targetDictionary;
    private DatTypeWithProperties? _targetDictionaryType;
    private IDictionarySourceNode? _targetRoot;

    internal IPropertySourceNode? CachedPropertyNode;
    internal DatProperty? CachedProperty;

    public readonly IParsingServices Services;
    public readonly ISourceFile File;
    public readonly AssetFileType FileType;
    public readonly SpecPropertyContext PropertyContext;

    private bool _hasDictCache;
    private bool _hasAssetDict;
    private bool _hasMetadataDict;

    private FileModel? _cachedModel;
    private SpecPropertyContext _cachedModelContext = (SpecPropertyContext)(-1);

    public PropertyBreadcrumbs RootBreadcrumbs
    {
        readonly get => _rootBreadcrumbs;
        set
        {
            if (_rootBreadcrumbs.Equals(in value))
                return;

            _targetDictionary = null;
            _targetDictionaryType = null;
            _rootBreadcrumbs = value;
            _targetDictionary = null;
        }
    }

    public AssetDatPropertyPosition RootPosition
    {
        readonly get => _rootPosition;
        set
        {
            if (_rootPosition == value)
                return;

            _targetRoot = null;
            _targetDictionary = null;
            _targetDictionaryType = null;
            _rootPosition = value;
            _targetDictionaryType = null;
            _targetDictionary = null;
            _targetRoot = null;
        }
    }

    /// <summary>
    /// Whether or not <see cref="File"/> has an "Asset" dictionary.
    /// </summary>
    public bool FileHasAssetDictionary
    {
        get
        {
            if (!_hasDictCache)
                CacheAssetDictionaries();

            return _hasAssetDict;
        }
    }
    /// <summary>
    /// Whether or not <see cref="File"/> has a "Metadata" dictionary.
    /// </summary>

    public bool FileHasMetadataDictionary
    {
        get
        {
            if (!_hasDictCache)
                CacheAssetDictionaries();

            return _hasMetadataDict;
        }
    }

    public FileEvaluationContext(IParsingServices services, ISourceFile sourceFile, AssetDatPropertyPosition root = AssetDatPropertyPosition.Root)
    {
        Services = services;
        File = sourceFile;
        _rootPosition = root;
        _rootBreadcrumbs = PropertyBreadcrumbs.Root;

        if (sourceFile == null)
            return;

        FileType = AssetFileType.FromFile(sourceFile, services.Database);
        PropertyContext = sourceFile.GetPropertyContext();
    }

    public void CreateSubContext([UnscopedRef] out FileEvaluationContext ctx, DatProperty property, int index = -1, LegacyExpansionFilter context = LegacyExpansionFilter.Modern)
    {
        CreateSubContextIntl(out ctx, index, property, context, static (bc, property, index, context) => bc.Combine(property, index, context));
    }

    public void CreateRootContext([UnscopedRef] out FileEvaluationContext ctx)
    {
        if (_rootBreadcrumbs.IsRoot)
        {
            ctx = this;
            return;
        }

        CreateSubContextIntl<DatProperty?>(out ctx, 0, null, LegacyExpansionFilter.Either, static (_, _, _, _) => PropertyBreadcrumbs.Root);
    }

    public void CreateSubContext([UnscopedRef] out FileEvaluationContext ctx, string key, int index = -1, LegacyExpansionFilter context = LegacyExpansionFilter.Modern)
    {
        CreateSubContextIntl(out ctx, index, key, context, static (bc, key, index, context) => bc.Combine(key, index, context));
    }

    public void CreateSubContext([UnscopedRef] out FileEvaluationContext ctx, int index, LegacyExpansionFilter context = LegacyExpansionFilter.Modern)
    {
        CreateSubContextIntl<DatProperty?>(out ctx, index, null, context, static (bc, _, index, context) => bc.Combine(index, context));
    }

    public void CreateSubContext([UnscopedRef] out FileEvaluationContext ctx, ISourceNode node, LegacyExpansionFilter context = LegacyExpansionFilter.Modern)
    {
        CreateSubContextIntl(out ctx, 0, node, context, static (bc, node, _, context) => bc.Combine(node, context));
    }

    private void CreateSubContextIntl<TState>(
        [UnscopedRef] out FileEvaluationContext ctx,
        int index,
        TState state,
        LegacyExpansionFilter filter,
        Func<PropertyBreadcrumbs, TState, int, LegacyExpansionFilter, PropertyBreadcrumbs> transformer
    )
    {
        ctx = new FileEvaluationContext(Services, File, RootPosition)
        {
            _targetRoot = _targetRoot,
            _rootBreadcrumbs = transformer(_rootBreadcrumbs, state, index, filter),
            _hasAssetDict = _hasAssetDict,
            _hasMetadataDict = _hasMetadataDict,
            _hasDictCache = _hasDictCache
        };
    }

    public bool CreateInNewContext(SpecPropertyContext context, [UnscopedRef] out FileEvaluationContext altContext)
    {
        ISourceFile? newFile;
        AssetDatPropertyPosition position;
        switch (context)
        {
            case SpecPropertyContext.Property:
            case SpecPropertyContext.CrossReferenceProperty:
                if (File is ILocalizationSourceFile lcl)
                {
                    IAssetSourceFile assetFile = lcl.Asset;
                    newFile = assetFile;
                    position = assetFile.GetAssetDataDictionary() != null ? AssetDatPropertyPosition.Asset : AssetDatPropertyPosition.Root;

                }
                else
                {
                    newFile = File;
                    position = AssetDatPropertyPosition.Root;
                }
                break;

            case SpecPropertyContext.Localization:
            case SpecPropertyContext.CrossReferenceLocalization:
                position = AssetDatPropertyPosition.Root;
                if (File is not IAssetSourceFile asset)
                {
                    newFile = File;
                    break;
                }

                newFile = asset.GetDefaultLocalizationFile(Services);
                break;

            default:
                newFile = File;
                position = AssetDatPropertyPosition.Root;
                break;
        }

        if (newFile == null)
        {
            altContext = default;
            return false;
        }

        altContext = new FileEvaluationContext(Services, newFile, position)
        {
            CachedProperty = CachedProperty,
            CachedPropertyNode = CachedPropertyNode
        };

        return true;
    }

    /// <summary>
    /// Gets the key filter in effect for the current breadcrumbs.
    /// </summary>
    public LegacyExpansionFilter GetKeyFilter()
    {
        if (DatObjectStack.TryGetCurrent(out ObjectStackContext? context))
        {
            return context.Context.ToKeyFilter();
        }

        return _rootBreadcrumbs.Length == 0 ? LegacyExpansionFilter.Either : _rootBreadcrumbs[^1].Filter;
    }

    /// <summary>
    /// Gets the key filter in effect for the current breadcrumbs.
    /// </summary>
    public bool MatchesKeyFilter(LegacyExpansionFilter filter)
    {
        if (filter is < LegacyExpansionFilter.Legacy or > LegacyExpansionFilter.Modern)
            return true;

        if (DatObjectStack.TryGetCurrent(out ObjectStackContext? context))
        {
            return SourceNodeExtensions.FilterMatches(filter, context.Context);
        }
        
        return _rootBreadcrumbs.Length == 0 || SourceNodeExtensions.FilterMatches(filter, _rootBreadcrumbs[^1].Filter);
    }

    /// <summary>
    /// Gets the root dictionary being targeted for this evaluation context based on <see cref="RootPosition"/>.
    /// This will always be one of the root dictionaries (the root, <c>Asset</c>, or <c>Metadata</c>).
    /// </summary>
    public bool TryGetTargetRoot([NotNullWhen(true)] out IDictionarySourceNode? targetRoot)
    {
        IDictionarySourceNode? cachedTargetRoot = _targetRoot;
        if (cachedTargetRoot != null)
        {
            targetRoot = cachedTargetRoot;
            return true;
        }

        IDictionarySourceNode rootDictionary = File;
        if (RootPosition != AssetDatPropertyPosition.Root)
        {
            if (rootDictionary is not IAssetSourceFile assetFile)
            {
                targetRoot = null;
                return false;
            }

            switch (RootPosition)
            {
                case AssetDatPropertyPosition.Asset:
                    IDictionarySourceNode? assetData = assetFile.GetAssetDataDictionary();
                    if (assetData != null)
                        rootDictionary = assetData;
                    else goto default;
                    break;

                case AssetDatPropertyPosition.Metadata:
                    IDictionarySourceNode? metadata = assetFile.GetMetadataDictionary();
                    if (metadata != null)
                        rootDictionary = metadata;
                    else goto default;
                    break;

                default:
                    targetRoot = null;
                    return false;
            }
        }

        targetRoot = rootDictionary;
        _targetRoot = rootDictionary;
        return true;
    }

    internal void LoadKnownTargetDictionary(IDictionarySourceNode dictNode, DatTypeWithProperties? objectType)
    {
        _targetDictionary = dictNode;
        _targetDictionaryType = objectType;
    }

    /// <summary>
    /// Gets the dictionary being targeted for this evaluation context.
    /// Usually this will be one of the root dictionaries (the root, <c>Asset</c>, or <c>Metadata</c>).
    /// </summary>
    public bool TryGetTargetDictionary(
        [NotNullWhen(true)] out IDictionarySourceNode? target,
        out DatTypeWithProperties? dictionaryType,
        out IDictionaryType? literalDictionaryType
    )
    {
        literalDictionaryType = null;
        IDictionarySourceNode? cachedTargetDictionary = _targetDictionary;
        DatTypeWithProperties? objectType = _targetDictionaryType;
        if (cachedTargetDictionary != null && objectType != null && _targetDictionary == cachedTargetDictionary)
        {
            target = cachedTargetDictionary;
            dictionaryType = objectType;
            return true;
        }

        if (!TryGetTargetRoot(out IDictionarySourceNode? rootDictionary))
        {
            target = null;
            dictionaryType = null;
            return false;
        }

        if (RootBreadcrumbs.IsRoot)
        {
            target = rootDictionary;
            dictionaryType = FileType.Information;
            return true;
        }

        if (!RootBreadcrumbs.TryTraceRelativeTo(
                rootDictionary,
                FileType.Information,
                out IAnyValueSourceNode? targetedValue,
                out IType? valueType,
                out _,
                ref this
            )
            || targetedValue is not IDictionarySourceNode dictionary)
        {
            target = null;
            dictionaryType = null;
            return false;
        }

        switch (valueType)
        {
            case DatTypeWithProperties propsType:
                _targetDictionary = dictionary;
                _targetDictionaryType = propsType;
                target = dictionary;
                dictionaryType = propsType;
                return true;

            case IDictionaryType dictType:
                _targetDictionaryType = null;
                target = dictionary;
                dictionaryType = null;
                literalDictionaryType = dictType;
                return true;

            default:
                target = null;
                dictionaryType = null;
                return false;
        }

    }

    private void CacheAssetDictionaries()
    {
        if (File is IAssetSourceFile a)
        {
            _hasAssetDict = a.GetAssetDataDictionary() != null;
            _hasMetadataDict = a.GetMetadataDictionary() != null;
        }
        else
        {
            _hasAssetDict = false;
            _hasMetadataDict = false;
        }

        _hasDictCache = true;
    }

    /// <summary>
    /// Gets the target node to read the given property.
    /// </summary>
    public bool TryGetTargetPropertyNodeForProperty(
        DatProperty property,
        [NotNullWhen(true)] out IPropertySourceNode? propertyNode
    )
    {
        if (CachedPropertyNode != null && CachedProperty == property)
        {
            propertyNode = CachedPropertyNode;
            return true;
        }

        if (!_hasDictCache)
        {
            CacheAssetDictionaries();
        }

        if (!property.AssetPosition.IsValidPosition(RootPosition, _hasAssetDict, _hasMetadataDict))
        {
            propertyNode = null;
            return false;
        }

        if (!TryGetTargetDictionary(out IDictionarySourceNode? dictionary, out _, out _))
        {
            propertyNode = null;
            return false;
        }

        return dictionary.TryGetProperty(property, ref this, out propertyNode, filter: GetKeyFilter());
    }

    public FileModel GetSemanticModel(SpecPropertyContext context = (SpecPropertyContext)(-1))
    {
        if (context < 0)
            context = File.GetPropertyContext();

        FileModel model;
        if (_cachedModelContext != context || _cachedModel == null)
        {
            model = Services.ModelProvider.GetSemanticModel(File, context);
            _cachedModel = model;
            _cachedModelContext = context;
        }
        else
        {
            model = _cachedModel;
            if (_cachedModelContext != context || model != _cachedModel || model == null)
            {
                model = Services.ModelProvider.GetSemanticModel(File, context);
                _cachedModel = model;
                _cachedModelContext = context;
            }
        }

        return model;
    }

    public readonly bool TryGetRelevantMap([NotNullWhen(true)] out RelevantMapInfo? mapInfo)
    {
        // todo
        mapInfo = null;
        return false;
    }
}

public class RelevantMapInfo;