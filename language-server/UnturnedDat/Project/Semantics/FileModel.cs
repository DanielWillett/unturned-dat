using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Project.Semantics;

/// <summary>
/// A semantic model for an Unturned data file.
/// </summary>
public sealed class FileModel : IReferencedPropertySink, IDiagnosticSink, IFileModelWithProperties
{
    private readonly IParsingServices _parsingServices;
    private List<PropertyNodeSpan>? _referencedProperties;
    private ImmutableArray<DatDiagnosticMessage>.Builder? _diagnostics;
    private IPropertySourceNode? _currentProperty;
    private volatile ImmutableDictionary<IPropertySourceNode, OneOrMore<FileModelProperty>>? _propertyMap;

    private ImmutableArray<FileModelProperty?>.Builder? _workingProperties;

    /// <summary>
    /// All properties in this file.
    /// </summary>
    public ImmutableArray<FileModelProperty?> Properties { get; private set; }

    /// <summary>
    /// The property context this model is describing.
    /// </summary>
    public SpecPropertyContext Context { get; }

    /// <summary>
    /// The current file this model represents.
    /// </summary>
    public ISourceFile SourceFile { get; private set; }

    /// <summary>
    /// Whether or not this model should collect diagnostics.
    /// </summary>
    public bool CollectDiagnostics { get; set; }

    /// <summary>
    /// List of diagnostics collected during the last rebuild.
    /// </summary>
    public ImmutableArray<DatDiagnosticMessage> Diagnostics { get; private set; }

    /// <summary>
    /// The lock for this file model.
    /// </summary>
    public TfmLock Lock { get; }

    /// <summary>
    /// The type of file being represented by this model.
    /// </summary>
    public DatFileType FileType { get; private set; }

    /// <summary>
    /// Gets or creates a map from root-level property nodes to their modeled properties.
    /// </summary>
    /// <remarks>Nodes not in the dictionary do not belong to a known property. Properties could come from other models in some cases.</remarks>
    public ImmutableDictionary<IPropertySourceNode, OneOrMore<FileModelProperty>> GetPropertyMap()
    {
        if (_propertyMap != null)
        {
            return _propertyMap;
        }

        lock (Lock)
        {
            return GetOrCreatePropertyMapLocked();
        }
    }

    internal FileModel(ISourceFile file, SpecPropertyContext context, IParsingServices parsingServices)
    {
        Context = context;
        _parsingServices = parsingServices;
        Lock = new TfmLock();
        SourceFile = file;
        FileType = null!;
    }

    /// <summary>
    /// Creates a <see cref="FileModel"/> from <paramref name="file"/> and rebuilds its property list.
    /// </summary>
    public static FileModel FromFile(ISourceFile file, SpecPropertyContext context, IParsingServices parsingServices)
    {
        FileModel model = new FileModel(file, context, parsingServices);
        model.Rebuild(file);
        return model;
    }

    /// <summary>
    /// Replaces the source file and rebuilds the property list.
    /// </summary>
    public void Rebuild(ISourceFile newFile)
    {
        lock (Lock)
        {
            SourceFile = newFile;
            FileEvaluationContext ctx = new FileEvaluationContext(_parsingServices, newFile);
            FileType = ctx.FileType.Information;
            RebuildFromRootIntl(newFile, ref ctx);
        }
    }

    /// <summary>
    /// Replaces the source file and rebuilds the property list, or if its the same file checks if it needs updating, rebuilding it if so.
    /// </summary>
    public void Rebuild(ISourceFile maybeNewFile, bool force)
    {
        lock (Lock)
        {
            ISourceFile file = SourceFile;
            if (maybeNewFile != file || Properties.IsDefault || FileType == null)
            {
                file = maybeNewFile;
                SourceFile = maybeNewFile;
            }
            else if (!force)
            {
                return;
            }

            FileEvaluationContext ctx = new FileEvaluationContext(_parsingServices, file);
            FileType = ctx.FileType.Information;
            RebuildFromRootIntl(file, ref ctx);
        }
    }

    /// <summary>
    /// Replaces the source file and rebuilds the property list, or if its the same file checks if it needs updating, rebuilding it if so.
    /// </summary>
    /// <remarks>Callers should have already locked <see cref="Lock"/>.</remarks>
    public void RebuildLocked(ISourceFile maybeNewFile, bool force)
    {
        ISourceFile file = SourceFile;
        if (!force && maybeNewFile == file)
        {
            return;
        }

        SourceFile = maybeNewFile;
        FileEvaluationContext ctx = new FileEvaluationContext(_parsingServices, maybeNewFile);
        FileType = ctx.FileType.Information;
        RebuildFromRootIntl(file, ref ctx);
    }

    private void RebuildFromRootIntl(ISourceFile file, ref FileEvaluationContext ctx)
    {
        ArraySegment<DatProperty> properties = FileType.GetPropertyMap(Context);
        _workingProperties ??= ImmutableArray.CreateBuilder<FileModelProperty?>(properties.Count);
        _workingProperties.Count = properties.Count;
        _referencedProperties?.Clear();
        _diagnostics?.Clear();
        _propertyMap = null;

        if (file is IAssetSourceFile assetFile)
        {
            IDictionarySourceNode? metadata = assetFile.GetMetadataDictionary();
            IDictionarySourceNode? asset = assetFile.GetAssetDataDictionary();
            if (metadata != null)
            {
                ctx.RootPosition = AssetDatPropertyPosition.Metadata;
                RebuildDictionary(metadata, ref ctx, properties);
            }
            if (asset != null)
            {
                ctx.RootPosition = AssetDatPropertyPosition.Asset;
                RebuildDictionary(asset, ref ctx, properties);
            }
            else
            {
                ctx.RootPosition = AssetDatPropertyPosition.Root;
                RebuildDictionary(file, ref ctx, properties, ignoreProperty: metadata?.Parent as IPropertySourceNode);
            }
        }
        else
        {
            RebuildDictionary(file, ref ctx, properties);
        }

        Properties = _workingProperties.MoveToImmutable();
        _workingProperties = null;
        _referencedProperties = null;
        if (CollectDiagnostics)
        {
            Diagnostics = _diagnostics?.MoveToImmutableOrCopy() ?? ImmutableArray<DatDiagnosticMessage>.Empty;
        }
        else
        {
            Diagnostics = default;
        }

        _diagnostics = null;
    }

    private void RebuildDictionary(IDictionarySourceNode dict, ref FileEvaluationContext ctx, ArraySegment<DatProperty> properties, IPropertySourceNode? ignoreProperty = null)
    {
        for (int i = 0; i < properties.Count; i++)
        {
            DatProperty property = properties.Array![properties.Offset + i];
            IPropertySourceNode? propertyNode = null;
            if (!property.AssetPosition.IsValidPosition(ctx.RootPosition, ctx.FileHasAssetDictionary, ctx.FileHasMetadataDictionary))
                continue;
            
            if (property.Keys.IsDefaultOrEmpty)
            {
                dict.TryGetProperty(property.Key, out propertyNode);
            }
            else foreach (DatPropertyKey key in property.Keys)
            {
                if (!ctx.MatchesKeyFilter(key.Filter) || !dict.TryGetProperty(key.Key, out propertyNode))
                    continue;

                if (key.Condition != null && !key.Condition.GetValueOrDefault(ref ctx, new Optional<bool>(false)).Value)
                {
                    propertyNode = null;
                    continue;
                }

                break;
            }

            bool needsDefaultValue = false;
            if (!property.Type.TryEvaluateType(out IType? propertyType, ref ctx))
            {
                needsDefaultValue = true;
            }
            else if (propertyNode == null && propertyType.TrimmingBehavior <= PropertySearchTrimmingBehavior.CreatesSiblingPropertiesInSameFile)
            {
                needsDefaultValue = true;
            }

            if (needsDefaultValue)
            {
                IValue? value;
                TypeParserResult result;
                IValue? defaultValue = property.GetIncludedDefaultValue(propertyNode != null);
                if (defaultValue == null)
                {
                    value = null;
                    result = TypeParserResult.MissingDefaultValue;
                }
                else if (defaultValue.TryCreateConcreteValue(ref ctx, out value))
                {
                    result = TypeParserResult.UsedDefaultValue;
                }
                else
                {
                    value = null;
                    result = TypeParserResult.Failed;
                }

                _workingProperties![i] = new FileModelProperty
                {
                    IsIncluded = false,
                    Value = new FileModelNonSemanticValue
                    {
                        Value = value,
                        Result = result,
                        Type = value.GetValueType() ?? propertyType!,
                        IsIncluded = false,
                        ValueNode = null,
                        Location = SpecPropertyContext.Unspecified
                    },
                    Property = property,
                    PrimaryPropertyNode = propertyNode == null ? default : new PropertyNodeSpan(propertyNode),
                    PropertyNodes = OneOrMore<PropertyNodeSpan>.Null,
                    Position = ctx.RootPosition,
                    Parent = this
                };
                continue;
            }

            if (ignoreProperty != null && propertyNode == ignoreProperty)
                continue;

#if __USE_REF_STRUCTS
            scoped
#endif
                ParseVisitor v;
#if __USE_REF_STRUCTS
            v.EvalContext = ref ctx;
#else
            v.EvalContext = ctx;
#endif
            v.Property = property;
            v.ParentNode = (IParentSourceNode?)propertyNode ?? dict;
            v.Value = null;
            v.File = this;
            v.Result = TypeParserResult.Failed;
            propertyType!.Visit(ref v);
#if !__USE_REF_STRUCTS
            ctx = v.EvalContext;
#endif
            OneOrMore<PropertyNodeSpan> propertyNodes = OneOrMore<PropertyNodeSpan>.Null;
            if (_referencedProperties is { Count: > 0 })
            {
                propertyNodes = new OneOrMore<PropertyNodeSpan>(_referencedProperties);
                _referencedProperties.Clear();
            }

            _workingProperties![i] = new FileModelProperty
            {
                IsIncluded = v.Result is TypeParserResult.Successful or TypeParserResult.UsedIncludedDefaultValue or TypeParserResult.MissingIncludedDefaultValue,
                Value = v.Value ?? new FileModelNonSemanticValue
                {
                    Value = null,
                    Result = TypeParserResult.Failed,
                    Type = propertyType,
                    IsIncluded = false,
                    ValueNode = propertyNode?.Value,
                    Location = SpecPropertyContext.Unspecified
                },
                Property = property,
                PrimaryPropertyNode = propertyNode == null ? default : new PropertyNodeSpan(propertyNode),
                PropertyNodes = propertyNodes,
                Position = ctx.RootPosition
            };
        }
    }

    private
#if __USE_REF_STRUCTS
        ref
#endif
        struct ParseVisitor : ITypeVisitor
    {
#if __USE_REF_STRUCTS
        public ref FileEvaluationContext EvalContext;
#else
        public FileEvaluationContext EvalContext;
#endif
        public IParentSourceNode ParentNode;
        public DatProperty Property;
        public FileModelValue? Value;
        public FileModel File;
        public TypeParserResult Result;
        public void Accept<TValue>(IType<TValue> type) where TValue : IEquatable<TValue>
        {
            TypeParserArgs<TValue> args = new TypeParserArgs<TValue>
            {
                Type = type,
                ParentNode = ParentNode,
                ValueNode = (ParentNode as IPropertySourceNode)?.Value,
                KeyFilter = LegacyExpansionFilter.Either,
                MissingValueBehavior = TypeParserMissingValueBehavior.FallbackToDefaultValue,
                Property = Property,
                ReferencedPropertySink = File
            };

            if (File.CollectDiagnostics)
                args.DiagnosticSink = File;

            Value = type.Parser.TryParseSemantic(ref args, ref EvalContext, out _);
            Result = args.Result;
        }
    }

    /// <summary>
    /// Determines whether or not the given <paramref name="property"/> was defined.
    /// </summary>
    public bool IsDefined(DatProperty property)
    {
        PropertyOrderFile.TypeKey key;
        key.TypeName = FileType.TypeName.Type;
        key.IsLocalization = Context == SpecPropertyContext.Localization;

        ImmutableArray<FileModelProperty?> props = Properties;
        if (!property.TryGetIndexInType(key, out int index) || index >= props.Length)
        {
            return false;
        }

        return props[index] is { IsIncluded: true };
    }

    /// <summary>
    /// Attempt to get a root property's semantic model from it's property node. Gets the first one, but multiple could be mapped to one property.
    /// If needed use <see cref="GetPropertyMap"/> instead to get all linked properties
    /// </summary>
    /// <param name="node">A node of the property to find.</param>
    /// <param name="propertyModel">The semantic property model.</param>
    /// <returns>Whether or not a property could be found.</returns>
    public bool TryGetRootPropertyFromNode(PropertyNodeSpan node, [NotNullWhen(true)] out FileModelProperty? propertyModel)
    {
        if (node.PropertyNode == null)
        {
            propertyModel = null;
            return false;
        }

        ImmutableDictionary<IPropertySourceNode, OneOrMore<FileModelProperty>> map = GetPropertyMap();
        return FindPropertyByNodeMap(map, node, out propertyModel);
    }

    /// <inheritdoc cref="TryGetPropertyFromNode(PropertyBreadcrumbs,PropertyNodeSpan,FileModelValue?,out FileModelProperty?)"/>
    public bool TryGetPropertyFromNode(
        PropertyBreadcrumbs breadcrumbs,
        PropertyNodeSpan node,
        [NotNullWhen(true)] out FileModelProperty? property)
    {
        return TryGetPropertyFromNode(breadcrumbs, node, null, out property);
    }

    /// <summary>
    /// Attempt to get a property's semantic model from it's property node.
    /// </summary>
    /// <param name="breadcrumbs">The breadcrumbs to the property's root position.</param>
    /// <param name="node">A node of the property to find.</param>
    /// <param name="startingValue">Optional starting position for the breadcrumbs.</param>
    /// <param name="propertyModel">The semantic property model.</param>
    /// <returns>Whether or not a property could be found.</returns>
    public bool TryGetPropertyFromNode(
        PropertyBreadcrumbs breadcrumbs,
        PropertyNodeSpan node,
        FileModelValue? startingValue,
        [NotNullWhen(true)] out FileModelProperty? propertyModel)
    {
        propertyModel = null;

        if (node.PropertyNode == null)
            return false;

        FileModelValue? modelValue = startingValue;
        IValue? valueFallback = startingValue?.Value;

        lock (Lock)
        {
            for (int i = 0; i < breadcrumbs.Length; ++i)
            {
                ref readonly PropertyBreadcrumbSection section = ref breadcrumbs[i];
                if (!TraceBreadcrumbSection(in section, ref modelValue, ref valueFallback))
                {
                    return false;
                }
            }

            if (valueFallback == null)
            {
                ImmutableDictionary<IPropertySourceNode, OneOrMore<FileModelProperty>> map = GetOrCreatePropertyMapLocked();
                return FindPropertyByNodeMap(map, node, out propertyModel);
            }

            return modelValue switch
            {
                FileModelDictionaryValue dictValue => FindPropertyByNode(dictValue.Properties!, node, out propertyModel),
                FileModelObjectValue objectValue => FindPropertyByNode(objectValue.Properties, node, out propertyModel),
                _ => false
            };
        }
    }

    /// <inheritdoc cref="TryGetPropertyFromSpec(PropertyBreadcrumbs,DatProperty,FileModelValue?,out FileModelProperty?)"/>
    public bool TryGetPropertyFromSpec(DatProperty property, [NotNullWhen(true)] out FileModelProperty? propertyModel)
    {
        PropertyOrderFile.TypeKey key;
        key.TypeName = FileType.TypeName.Type;
        key.IsLocalization = Context == SpecPropertyContext.Localization;

        ImmutableArray<FileModelProperty?> props = Properties;
        if (!property.TryGetIndexInType(key, out int index) || index >= props.Length)
        {
            propertyModel = null;
            return false;
        }

        propertyModel = props[index];
        return propertyModel != null;
    }

    /// <inheritdoc cref="TryGetPropertyFromSpec(PropertyBreadcrumbs,DatProperty,FileModelValue?,out FileModelProperty?)"/>
    public bool TryGetPropertyFromSpec(
        PropertyBreadcrumbs breadcrumbs,
        DatProperty property,
        [NotNullWhen(true)] out FileModelProperty? propertyModel)
    {
        return TryGetPropertyFromSpec(breadcrumbs, property, null, out propertyModel);
    }

    /// <summary>
    /// Attempt to get a property's semantic model from it's property node.
    /// </summary>
    /// <param name="breadcrumbs">The breadcrumbs to the property's root position.</param>
    /// <param name="property">The <see cref="DatProperty"/> value from the spec.</param>
    /// <param name="startingValue">Optional starting position for the breadcrumbs.</param>
    /// <param name="propertyModel">The semantic property model.</param>
    /// <returns>Whether or not a value could be determined.</returns>
    public bool TryGetPropertyFromSpec(
        PropertyBreadcrumbs breadcrumbs,
        DatProperty property,
        FileModelValue? startingValue,
        [NotNullWhen(true)] out FileModelProperty? propertyModel)
    {
        propertyModel = null;

        FileModelValue? modelValue = startingValue;
        IValue? valueFallback = startingValue?.Value;

        lock (Lock)
        {
            for (int i = 0; i < breadcrumbs.Length; ++i)
            {
                ref readonly PropertyBreadcrumbSection section = ref breadcrumbs[i];
                if (!TraceBreadcrumbSection(in section, ref modelValue, ref valueFallback))
                {
                    return false;
                }
            }

            if (valueFallback == null)
            {
                return TryGetPropertyFromSpec(property, out propertyModel);
            }

            return modelValue is FileModelObjectValue objValue && FindPropertyBySpec(objValue, property, out propertyModel);
        }
    }

    /// <inheritdoc cref="TryGetBreadcrumbRoot(PropertyBreadcrumbs,FileModelValue?,out FileModelValue?,out IValue?)"/>
    public bool TryGetBreadcrumbRoot(
        PropertyBreadcrumbs breadcrumbs,
        [NotNullWhen(true)] out FileModelValue? semanticValue,
        [NotNullWhen(true)] out IValue? value)
    {
        return TryGetBreadcrumbRoot(breadcrumbs, null, out semanticValue, out value);
    }

    /// <summary>
    /// Attempt to get the root value of the given <paramref name="breadcrumbs"/>, such as the object, dictionary, or list the target would be in.
    /// Note that root breadcrumbs will fail this.
    /// </summary>
    /// <param name="breadcrumbs">The breadcrumbs to trace.</param>
    /// <param name="startingValue">Optional starting position for the breadcrumbs.</param>
    /// <param name="semanticValue">The semantic value model.</param>
    /// <param name="value">The value that was parsed for this root object.</param>
    /// <returns>Whether or not a value could be determined.</returns>
    public bool TryGetBreadcrumbRoot(
        PropertyBreadcrumbs breadcrumbs,
        FileModelValue? startingValue,
        [NotNullWhen(true)] out FileModelValue? semanticValue,
        [NotNullWhen(true)] out IValue? value)
    {
        value = null;
        semanticValue = null;

        FileModelValue? modelValue = startingValue;
        IValue? valueFallback = startingValue?.Value;

        lock (Lock)
        {
            for (int i = 0; i < breadcrumbs.Length; ++i)
            {
                ref readonly PropertyBreadcrumbSection section = ref breadcrumbs[i];
                if (!TraceBreadcrumbSection(in section, ref modelValue, ref valueFallback))
                {
                    return false;
                }
            }

            if (valueFallback == null || modelValue == null)
            {
                return false;
            }

            value = valueFallback;
            semanticValue = modelValue;
            return true;
        }
    }

    /// <inheritdoc cref="TryGetBreadcrumbRoot(PropertyBreadcrumbs,FileModelValue?,out IValue?)"/>
    public bool TryGetBreadcrumbRoot(
        PropertyBreadcrumbs breadcrumbs,
        [NotNullWhen(true)] out IValue? value)
    {
        return TryGetBreadcrumbRoot(breadcrumbs, null, out value);
    }

    /// <summary>
    /// Attempt to get the root value of the given <paramref name="breadcrumbs"/>, such as the object, dictionary, or list the target would be in.
    /// Note that root breadcrumbs will fail this.
    /// </summary>
    /// <param name="breadcrumbs">The breadcrumbs to trace.</param>
    /// <param name="startingValue">Optional starting position for the breadcrumbs.</param>
    /// <param name="value">The value that was parsed for this root object.</param>
    /// <returns>Whether or not a value could be determined.</returns>
    public bool TryGetBreadcrumbRoot(
        PropertyBreadcrumbs breadcrumbs,
        FileModelValue? startingValue,
        [NotNullWhen(true)] out IValue? value)
    {
        value = null;

        FileModelValue? modelValue = startingValue;
        IValue? valueFallback = startingValue?.Value;

        lock (Lock)
        {
            for (int i = 0; i < breadcrumbs.Length; ++i)
            {
                ref readonly PropertyBreadcrumbSection section = ref breadcrumbs[i];
                if (!TraceBreadcrumbSection(in section, ref modelValue, ref valueFallback))
                {
                    return false;
                }
            }

            if (valueFallback == null)
            {
                return false;
            }

            value = valueFallback;
            return true;
        }
    }

    private bool TraceBreadcrumbSection(
        in PropertyBreadcrumbSection section,
        ref FileModelValue? modelValue,
        ref IValue? valueFallback)
    {
        if (section.IsRootReference)
        {
            modelValue = null;
            valueFallback = null;
            return true;
        }

        switch (section.Property)
        {
            case DatProperty prop:
                if (valueFallback == null)
                {
                    if (!TryGetPropertyFromSpec(prop, out FileModelProperty? p))
                    {
                        return false;
                    }

                    modelValue = p.Value;
                    valueFallback = modelValue.Value;
                }
                else if (modelValue is FileModelObjectValue objectValue)
                {
                    if (!FindPropertyBySpec(objectValue, prop, out FileModelProperty? p))
                    {
                        return false;
                    }

                    modelValue = p.Value;
                    valueFallback = modelValue.Value;
                }
                else if (valueFallback is DatObjectValue objValue)
                {
                    if (!objValue.TryGetProperty(prop, out DatObjectPropertyValue propertyValue))
                    {
                        return false;
                    }

                    valueFallback = propertyValue.Value;
                    modelValue = null;
                }
                else
                {
                    return false;
                }

                break;

            case string propName:
                if (modelValue == null && valueFallback == null)
                {
                    if (!FindPropertyByKey(Properties, propName, out FileModelProperty? p))
                    {
                        return false;
                    }

                    modelValue = p.Value;
                    valueFallback = modelValue.Value;
                }
                else if (modelValue is FileModelDictionaryValue dictValue)
                {
                    if (!FindPropertyByKey(dictValue.Properties!, propName, out FileModelProperty? p))
                    {
                        return false;
                    }

                    modelValue = p.Value;
                    valueFallback = modelValue.Value;
                }
                else if (modelValue is FileModelObjectValue objectValue)
                {
                    if (!FindPropertyByKey(objectValue.Properties, propName, out FileModelProperty? p))
                    {
                        return false;
                    }

                    modelValue = p.Value;
                    valueFallback = modelValue.Value;
                }
                else if (valueFallback is DatObjectValue objValue)
                {
                    if (!objValue.TryGetProperty(propName, out DatObjectPropertyValue propertyValue))
                    {
                        return false;
                    }

                    valueFallback = propertyValue.Value;
                    modelValue = null;
                }
                else if (valueFallback != null)
                {
                    NonSemanticValueVisitor v = default;
                    v.Key = propName;
                    if (!valueFallback.VisitConcreteValueUnsafe(ref v) || v.ValueFallback == null)
                        return false;

                    valueFallback = v.ValueFallback;
                }
                else
                {
                    return false;
                }

                break;
        }

        if (section.Index != -1)
        {
            if (modelValue is FileModelListValue listValue)
            {
                int index = section.GetIndex(listValue.Elements.Length);
                if (index < 0 || index >= listValue.Elements.Length)
                    return false;

                modelValue = listValue.Elements[index].Value;
                valueFallback = modelValue.Value;
            }
            else if (valueFallback != null)
            {
                NonSemanticValueVisitor v = default;
                v.Index = section.Index;
                if (!valueFallback.VisitConcreteValueUnsafe(ref v) || v.ValueFallback == null)
                    return false;

                valueFallback = v.ValueFallback;
            }
            else return false;
        }

        return true;
    }

    private
#if __USE_REF_STRUCTS
        ref
#endif
        struct NonSemanticValueVisitor : IValueVisitor, IEquatableArrayVisitor, IDictionaryPairVisitor
    {
        private IType? _outerType;

        public IValue? ValueFallback;
        public int Index;
        public string? Key;
        public void Accept<TValue>(IType<TValue> type, Optional<TValue> value) where TValue : IEquatable<TValue>
        {
            if (value.Value is not IEquatableArray<TValue> array)
                return;

            _outerType = type;
            array.Visit(ref this);
        }

        public void Accept<T>(EquatableArray<T> array) where T : IEquatable<T>
        {
            if (Key != null)
            {
                // dictionary
                if (default(T) is IDictionaryPair<T> pair)
                {
                    pair.TryVisitKey(ref this, Key, array, StringComparison.OrdinalIgnoreCase);
                }

                return;
            }

            if (_outerType is not IListType { ElementType: IType<T> type })
            {
                return;
            }

            int index = Index;
            if (index < 0)
            {
                index = new PropertyBreadcrumbSection(LegacyExpansionFilter.Either, index).GetIndex(array.Array.Length);
            }

            if (index < 0 || index >= array.Array.Length)
                return;

            T value = array.Array[index];
            ValueFallback = type.CreateValue(new Optional<T>(value));
        }

        public void Accept<TElementType>(in DictionaryPair<TElementType> pair)
            where TElementType : IEquatable<TElementType>?
        {
#pragma warning disable CS8631 // nullable ref types its just wrong idk
            if (_outerType is not IDictionaryType { ValueType: IType<TElementType> valueType })
#pragma warning restore CS8631
            {
                return;
            }

            ValueFallback = valueType.CreateValue(new Optional<TElementType>(pair.Value));
        }
    }

    private static bool FindPropertyByKey(ImmutableArray<FileModelProperty?> props, string propName, [NotNullWhen(true)] out FileModelProperty? property)
    {
        foreach (FileModelProperty? p in props)
        {
            if (p == null)
                continue;

            if (p.Property != null)
            {
                if (p.Property.Context == SpecPropertyContext.BundleAsset)
                    break;
                if (!string.Equals(p.Property.Key, propName, StringComparison.OrdinalIgnoreCase))
                    continue;
            }
            else if (p.PrimaryPropertyNode is { PropertyNode: { } } primary)
            {
                if (!primary.StringEquals(propName, StringComparison.OrdinalIgnoreCase))
                    continue;
            }
            else
            {
                // legacy expanded nodes aren't really supported here but not likely to ever be needed
                continue;
            }

            property = p;
            return true;
        }

        property = null;
        return false;
    }

    private static bool FindPropertyByNode(ImmutableArray<FileModelProperty?> props, PropertyNodeSpan span, [NotNullWhen(true)] out FileModelProperty? property)
    {
        IPropertySourceNode node = span.PropertyNode!;
        foreach (FileModelProperty? p in props)
        {
            if (p == null)
                continue;

            PropertyNodeSpan prim = p.PrimaryPropertyNode;
            if (prim.PropertyNode != node || !prim.Contains(span))
                continue;

            property = p;
            return true;
        }
        
        foreach (FileModelProperty? p in props)
        {
            if (p == null)
                continue;

            foreach (PropertyNodeSpan n in p.PropertyNodes)
            {
                if (n.PropertyNode != node || !n.Contains(span))
                    continue;

                property = p;
                return true;
            }
        }

        property = null;
        return false;
    }

    private static bool FindPropertyByNodeMap(
        ImmutableDictionary<IPropertySourceNode, OneOrMore<FileModelProperty>> map,
        PropertyNodeSpan node,
        [NotNullWhen(true)] out FileModelProperty? propertyModel)
    {
        if (!map.TryGetValue(node.PropertyNode!, out OneOrMore<FileModelProperty> propertyModels) || propertyModels.IsNull)
        {
            propertyModel = null;
            return false;
        }

        foreach (FileModelProperty prop in propertyModels)
        {
            if (!prop.TryFindSpan(node.PropertyNode!, out PropertyNodeSpan span) || !span.Contains(node))
            {
                continue;
            }

            propertyModel = prop;
            return true;
        }

        propertyModel = propertyModels.First();
        return true;
    }

    private bool FindPropertyBySpec(FileModelObjectValue objectValue, DatProperty spec, [NotNullWhen(true)] out FileModelProperty? property)
    {
        PropertyOrderFile.TypeKey tk;
        tk.IsLocalization = Context == SpecPropertyContext.Localization;
        tk.TypeName = objectValue.Type.TypeName.Type;
        if (!spec.TryGetIndexInType(tk, out int index) || index >= objectValue.Properties.Length || index < 0)
        {
            property = null;
            return false;
        }

        property = objectValue.Properties[index];
        return property != null;
    }

    private ImmutableDictionary<IPropertySourceNode, OneOrMore<FileModelProperty>> GetOrCreatePropertyMapLocked()
    {
        if (_propertyMap != null)
        {
            return _propertyMap;
        }

        ImmutableArray<FileModelProperty?> props = Properties;

        ImmutableDictionary<IPropertySourceNode, OneOrMore<FileModelProperty>>.Builder bldr = ImmutableDictionary.CreateBuilder<IPropertySourceNode, OneOrMore<FileModelProperty>>();

        foreach (FileModelProperty? property in props)
        {
            if (property != null)
                IndexProperty(property, bldr);
        }

        // add properties from the other context if it's possible those could be involved.
        if (FileType is { HasLocalizationProperties: true, TrimmingBehavior: >= PropertySearchTrimmingBehavior.CreatesOtherPropertiesInLinkedFiles })
        {
            ISourceFile file = SourceFile;

            FileModel? otherContextModel = null;
            if (file is ILocalizationSourceFile lcl)
            {
                otherContextModel = _parsingServices.ModelProvider.GetSemanticModel(lcl.Asset, SpecPropertyContext.Property);
            }
            else if (file is IAssetSourceFile asset)
            {
                ILocalizationSourceFile? defaultLocFile = asset.GetDefaultLocalizationFile(_parsingServices);
                if (defaultLocFile != null)
                {
                    otherContextModel = _parsingServices.ModelProvider.GetSemanticModel(defaultLocFile, SpecPropertyContext.Localization);
                }
            }
            else
            {
                otherContextModel = null;
            }

            if (otherContextModel != null)
            {
                foreach (FileModelProperty? property in otherContextModel.Properties)
                {
                    if (property != null)
                        IndexProperty(property, bldr);
                }
            }
        }

        ImmutableDictionary<IPropertySourceNode, OneOrMore<FileModelProperty>> p = bldr.ToImmutable();
        _propertyMap = p;
        return p;

        static void AddOrUpdate(
            ImmutableDictionary<IPropertySourceNode, OneOrMore<FileModelProperty>>.Builder bldr,
            IPropertySourceNode node,
            FileModelProperty propModel
        )
        {
            if (bldr.TryGetValue(node, out OneOrMore<FileModelProperty> oom))
            {
                bldr[node] = oom.Add(propModel);
            }
            else
            {
                bldr.Add(node, new OneOrMore<FileModelProperty>(propModel));
            }
        }

        static void IndexProperty(FileModelProperty property, ImmutableDictionary<IPropertySourceNode, OneOrMore<FileModelProperty>>.Builder bldr)
        {
            if (property.PrimaryPropertyNode.PropertyNode != null)
            {
                AddOrUpdate(bldr, property.PrimaryPropertyNode.PropertyNode, property);
            }

            foreach (PropertyNodeSpan node in property.PropertyNodes)
            {
                if (node.PropertyNode != null)
                    AddOrUpdate(bldr, node.PropertyNode, property);
            }

            IndexValue(property.Value, bldr);
        }

        static void IndexValue(FileModelValue? value, ImmutableDictionary<IPropertySourceNode, OneOrMore<FileModelProperty>>.Builder bldr)
        {
            switch (value)
            {
                case FileModelObjectValue { Context: PropertyResolutionContext.Legacy } obj:
                    foreach (FileModelProperty? prop in obj.Properties)
                    {
                        if (prop != null)
                            IndexProperty(prop, bldr);
                    }

                    break;

                case FileModelListValue { Context: PropertyResolutionContext.Legacy } list:
                    foreach (FileModelListElement elem in list.Elements)
                    {
                        IndexValue(elem.Value, bldr);
                    }

                    break;
            }
        }
    }

    void IReferencedPropertySink.AcceptReferencedProperty(PropertyNodeSpan property)
    {
        _referencedProperties ??= new List<PropertyNodeSpan>(4);
        _referencedProperties.Add(property);
    }

    void IReferencedPropertySink.AcceptDereferencedProperty(IPropertySourceNode property)
    {
        if (_currentProperty == property)
            _currentProperty = null;
    }

    void IDiagnosticSink.AcceptDiagnostic(in DatDiagnosticMessage diagnostic)
    {
        if (!CollectDiagnostics)
            return;

        _diagnostics ??= ImmutableArray.CreateBuilder<DatDiagnosticMessage>(16);
        _diagnostics.Add(diagnostic);
    }

    PropertyResolutionContext IFileModelWithProperties.Context => PropertyResolutionContext.Unknown;
}