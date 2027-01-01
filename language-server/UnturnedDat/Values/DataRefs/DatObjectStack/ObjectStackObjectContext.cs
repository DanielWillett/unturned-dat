using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Values;

/// <summary>
/// Pushed to the <see cref="DatObjectStack"/> when parsing a <see cref="DatCustomType"/>.
/// </summary>
internal sealed class ObjectStackObjectContext : ObjectStackContext, ITypeVisitor, IReferencedPropertySink
{
    private FileEvaluationContext _evalContext;
    private TypeParserArgs<DatObjectValue> _parserArgs;
    private FileEvaluationContext _altEvalContext;

    // Unspecified = failed to setup alt context
    private SpecPropertyContext _altEvalFileType;

    private readonly DatProperty[] _propertyMap;
    private DatObjectPropertyValue[]? _values;

    // [i * 2] = value started being parsed, [i * 2 + 1] = value finished parsing
    private LightweightBitArray _propertyVisitedMap;

    private ImmutableArray<FileModelProperty?>.Builder? _propertyListBuilder;
    private Stack<PooledList<PropertyNodeSpan>>? _propertySpanBuffer;
    private PooledList<PropertyNodeSpan>? _propertySpanBufferCache;

    public DatCustomType Type { get; }
    public ObjectContextType ObjectContext { get; }

    public DatProperty? Property => _parserArgs.Property;

    private string? _baseKey;
    private bool? _explicitlyReferencedParentNode;
    private bool _implicitlyReferencedParentNode;
    private int _referenceCount;

    public enum ObjectContextType
    {

        /// <summary>
        /// Reading an actual object value.
        /// </summary>
        Object,

        /// <summary>
        /// Reading the <see cref="DatProperty.DefaultValue"/> or <see cref="DatProperty.IncludedDefaultValue"/>.
        /// </summary>
        DefaultValue,

        /// <summary>
        /// Reading a value using the <see cref="DatCustomType.StringParseableType"/>.
        /// </summary>
        StringParsableValue,

        /// <summary>
        /// Reading the value from <see cref="DatCustomType.StringDefaultValue"/>.
        /// </summary>
        StringDefaultValue,

        /// <summary>
        /// Reading an object from a list node value.
        /// </summary>
        UnexpectedListNode,

        /// <summary>
        /// Reading a legacy object from a dictionary node value.
        /// </summary>
        UnexpectedDictionaryNode,

        /// <summary>
        /// Reading a modern object from a string node value.
        /// </summary>
        UnexpectedValueNode,

        /// <summary>
        /// No value was given for a modern object.
        /// </summary>
        NoValueGiven
    }

    internal ObjectStackObjectContext(
        PropertyResolutionContext context,
        DatCustomType type,
        ref FileEvaluationContext evalContext,
        ref TypeParserArgs<DatObjectValue> parserArgs,
        ObjectContextType objectContext)
    : base(context)
    {
        ObjectContext = objectContext;
        Type = type;
        _evalContext = evalContext;
        _parserArgs = parserArgs;
        _propertyMap = type.AllPropertiesMap;

        _altEvalFileType = _evalContext.PropertyContext is SpecPropertyContext.Localization or SpecPropertyContext.CrossReferenceLocalization
            ? SpecPropertyContext.Property
            : SpecPropertyContext.Localization;

        _propertyVisitedMap = new LightweightBitArray(_propertyMap.Length * 2);
    }

    /// <summary>
    /// Get the value of a property while the object is being read.
    /// </summary>
    /// <remarks>This is here so later object properties can be referenced by other properties in the same object without creating infinite loops or extra work.</remarks>
    public bool TryGetPropertyValue(DatProperty property, [NotNullWhen(true)] out IValue? value)
    {
        int index = Array.IndexOf(_propertyMap, property);
        if (index < 0)
            throw new ArgumentException($@"Property {property.FullName} doesn't belong to {Type.TypeName.GetTypeName()}.", nameof(property));

        if (_values == null)
            throw new InvalidOperationException("Not currently being parsed.");

        if (_propertyVisitedMap[index * 2])
        {
            if (!_propertyVisitedMap[index * 2 + 1])
            {
                throw new InvalidOperationException($"Circular reference detected near {property.FullName}.");
            }

            value = _values[index].Value;
            return value != null;

        }

        if (!TryVisitProperty(index, out _, out _, out _))
        {
            value = null;
            return false;
        }

        value = _values[index].Value;
        return true;
    }

    private bool _anyPassed, _anyDidntUseDefaultValue;

    internal void ParseObjectIntl(ref DatCustomType.ReadResult result)
    {
        if (_propertyMap.Length == 0)
        {
            DatObjectValue v = new DatObjectValue(Type, ImmutableArray<DatObjectPropertyValue>.Empty);
            result.Value = v;
            if (result.ReadModel)
            {
                result.Model = new FileModelObjectValue
                {
                    Properties = ImmutableArray<FileModelProperty?>.Empty,
                    Context = Context,
                    Type = Type,
                    ValueNode = Context == PropertyResolutionContext.Modern ? _parserArgs.ValueNode as IDictionarySourceNode : null,
                    IsIncluded = true,
                    Location = SpecPropertyContext.Unspecified,
                    Result = TypeParserResult.Successful,
                    Value = v
                };
            }

            _parserArgs.Result = TypeParserResult.Successful;
            result.Success = true;
            return;
        }

        _anyPassed = false;
        _anyDidntUseDefaultValue = false;

        DatObjectPropertyValue[] values = new DatObjectPropertyValue[_propertyMap.Length];

        if (Context == PropertyResolutionContext.Legacy)
        {
            string? baseKey = _parserArgs.BaseKey;
            if (!string.IsNullOrEmpty(baseKey) && baseKey[^1] != '_')
            {
                baseKey += "_";
            }

            _baseKey = baseKey;

            _explicitlyReferencedParentNode = null;
            _implicitlyReferencedParentNode = false;
        }

        if (result.ReadModel)
        {
            _propertyListBuilder = ImmutableArray.CreateBuilder<FileModelProperty?>(values.Length);
            _propertyListBuilder.Count = values.Length;
        }

        ImmutableArray<FileModelProperty?> properties = default;

        _values = values;
        try
        {
            for (int i = 0; i < _propertyMap.Length; ++i)
            {
                if (_propertyVisitedMap[i * 2])
                    continue;

                if (TryVisitProperty(i, out _, out _, out _))
                    continue;

                DatProperty property = _propertyMap[i];
                IValue? defaultValue = property.DefaultValue;
                if (defaultValue == null)
                {
                    IType? type;
                    if (property.Context == _evalContext.PropertyContext)
                    {
                        if (!property.Type.TryEvaluateType(out type, ref _evalContext))
                            type = StringType.Instance;
                    }
                    else
                    {
                        if (!property.Type.TryEvaluateType(out type, ref _altEvalContext))
                            type = StringType.Instance;
                    }

                    defaultValue = Value.Null(type);
                }

                _values[i] = new DatObjectPropertyValue(defaultValue, property);
            }
        }
        finally
        {
            _values = null;
            _baseKey = null;
            if (_propertyListBuilder != null)
            {
                properties = _propertyListBuilder.MoveToImmutableOrCopy();
                _propertyListBuilder = null;
            }
            if (_propertySpanBuffer != null)
            {
                StackPool<PooledList<PropertyNodeSpan>>.Return(_propertySpanBuffer);
                _propertySpanBuffer = null;
            }
        }

        // was legacy base property referenced? ex. was "Condition_0" referenced instead of just it's properties, like "Condition_0_ID"
        if (Context == PropertyResolutionContext.Legacy
            && (_implicitlyReferencedParentNode ? _explicitlyReferencedParentNode is false : _explicitlyReferencedParentNode is not true)
            && _parserArgs.ParentNode is IPropertySourceNode prop)
        {
            _parserArgs.ReferencedPropertySink?.AcceptDereferencedProperty(prop);
        }

        if (!_anyPassed && Context == PropertyResolutionContext.Legacy)
        {
            if (_parserArgs.MissingValueBehavior != TypeParserMissingValueBehavior.FallbackToDefaultValue
                || _parserArgs.Property == null
                || !_parserArgs.Property.TryEvaluateDefaultValue(_parserArgs.ParentNode is IPropertySourceNode, ref _evalContext, out Optional<DatObjectValue> parsedObject, out _parserArgs.Result)
                || !parsedObject.HasValue)
            {
                return;
            }

            result.Value = parsedObject;
            result.Success = true;

            if (result.ReadModel)
            {
                result.Model = new FileModelNonSemanticValue
                {
                    Value = parsedObject.Value,
                    Result = _parserArgs.Result,
                    Type = Type,
                    ValueNode = null,
                    IsIncluded = false,
                    Location = SpecPropertyContext.Unspecified
                };
            }

            return;
        }

        if (!_anyDidntUseDefaultValue && (Context == PropertyResolutionContext.Legacy || _parserArgs.ValueNode is not IDictionarySourceNode))
        {
            switch (_parserArgs.MissingValueBehavior)
            {
                default:
                case TypeParserMissingValueBehavior.ErrorOnlyIfValueNotProvided:
                    if (_parserArgs.ParentNode is not IPropertySourceNode)
                        goto case TypeParserMissingValueBehavior.FallbackToDefaultValue;

                    goto case TypeParserMissingValueBehavior.ErrorIfValueOrPropertyNotProvided;

                case TypeParserMissingValueBehavior.ErrorIfValueOrPropertyNotProvided:
                    if (Context == PropertyResolutionContext.Modern)
                        _parserArgs.DiagnosticSink?.UNT2004_NoDictionary(ref _parserArgs, _parserArgs.ParentNode);
                    else
                        _parserArgs.DiagnosticSink?.UNT2004_NoValue(ref _parserArgs, _parserArgs.ParentNode);
                    goto default;

                case TypeParserMissingValueBehavior.FallbackToDefaultValue:
                    bool useIncludedDefault = _parserArgs.ParentNode is IPropertySourceNode;
                    if (_parserArgs.Property == null)
                    {
                        _parserArgs.Result = useIncludedDefault
                            ? TypeParserResult.MissingIncludedDefaultValue
                            : TypeParserResult.MissingDefaultValue;
                        return;
                    }

                    bool success = _parserArgs.Property.TryEvaluateDefaultValue(
                        useIncludedDefault,
                        ref _evalContext,
                        out Optional<DatObjectValue> parsedObjectOpt,
                        out _parserArgs.Result
                    );

                    if (!success || !parsedObjectOpt.HasValue)
                        return;

                    result.Value = parsedObjectOpt;
                    if (result.ReadModel)
                    {
                        result.Model = new FileModelObjectValue
                        {
                            Type = Type,
                            Value = parsedObjectOpt.Value,
                            IsIncluded = false,
                            Location = SpecPropertyContext.Unspecified,
                            Result = _parserArgs.Result,
                            ValueNode = null,
                            Context = Context,
                            Properties = properties
                        };
                    }

                    result.Success = true;
                    return;
            }
        }

        _parserArgs.Result = TypeParserResult.Successful;

        DatObjectValue obj = new DatObjectValue(Type, values.UnsafeFreeze(), isConcrete: true);

        if (result.ReadModel)
        {
            result.Model = new FileModelObjectValue
            {
                Type = Type,
                Value = obj,
                IsIncluded = false,
                Location = SpecPropertyContext.Unspecified,
                Result = TypeParserResult.Successful,
                ValueNode = null,
                Properties = properties,
                Context = Context
            };
        }

        result.Success = true;
        result.Value = new Optional<DatObjectValue>(obj);
    }

    private bool TryVisitProperty(int index, out bool isIncluded, out bool hasValue, out bool isInconclusive)
    {
        try
        {
            DatProperty property = _propertyMap[index];

            isIncluded = false;
            hasValue = false;
            isInconclusive = false;

            // before evaluating anything (type)
            _propertyVisitedMap[index * 2] = true;
            _values![index] = new DatObjectPropertyValue(NullValue.Instance, property);

            // alternate context is used when, for example, an asset file is reading an object that also has a localization property
            // the alt context has a reference to the localization file instead.
            bool useAltContext;
            switch (property.Context)
            {
                case SpecPropertyContext.Localization:
                case SpecPropertyContext.CrossReferenceLocalization:
                    useAltContext = _altEvalFileType == SpecPropertyContext.Localization;
                    break;

                case SpecPropertyContext.BundleAsset:
                    // todo
                    isInconclusive = true;
                    return false;

                default:
                    useAltContext = _altEvalFileType == SpecPropertyContext.Property;
                    break;
            }

            if (useAltContext && _altEvalContext.File == null)
            {
                if (_altEvalFileType == SpecPropertyContext.Unspecified || !SetupAltContext())
                {
                    if (_evalContext.PropertyContext is SpecPropertyContext.Localization or SpecPropertyContext.CrossReferenceLocalization)
                        _parserArgs.DiagnosticSink?.UNT1030_RequiredAsset(ref _parserArgs, property.GetFirstKey(Context.ToKeyFilter()));
                    else
                        _parserArgs.DiagnosticSink?.UNT1030_RequiredLocal(ref _parserArgs, property.GetFirstKey(Context.ToKeyFilter()));
                    return false;
                }
            }

            scoped ref FileEvaluationContext ctx = ref _evalContext;
            if (useAltContext)
                ctx = ref _altEvalContext;

            if (!property.Type.TryEvaluateType(out IType? propertyType, ref ctx))
            {
                return false;
            }

            // find relevant property node
            bool foundProperty;
            IDictionarySourceNode? parentDictionary;
            IPropertySourceNode? propertyNode;
            int propertySpanOffset = 0;
            if (Context == PropertyResolutionContext.Legacy)
            {
                if (useAltContext)
                {
                    parentDictionary = _altEvalContext.File!;
                }
                else
                {
                    // parent dictionary is the dictionary the parent property is contained in
                    parentDictionary = _parserArgs.ParentNode as IDictionarySourceNode ?? (_parserArgs.ParentNode as IPropertySourceNode)?.Parent as IDictionarySourceNode;
                    if (parentDictionary == null)
                        throw new InvalidOperationException("Parent node should be a property or dictionary.");
                }

                foundProperty = parentDictionary.TryGetProperty(property, ref ctx, out propertyNode, LegacyExpansionFilter.Legacy, _baseKey);
                if (foundProperty)
                {
                    propertySpanOffset = _parserArgs.GetBaseKeyOffset(propertyNode!.Key);
                    if (propertyNode == _parserArgs.ParentNode)
                        _implicitlyReferencedParentNode = true;
                }
            }
            else
            {
                if (useAltContext)
                {
                    parentDictionary = _altEvalContext.File!;
                }
                else
                {
                    // parent dictionary is this object's dictionary
                    parentDictionary = _parserArgs.ValueNode as IDictionarySourceNode;
                    if (parentDictionary == null)
                        throw new InvalidOperationException("Value node should be a dictionary.");
                }

                foundProperty = parentDictionary.TryGetProperty(property, ref ctx, out propertyNode, LegacyExpansionFilter.Modern);
            }

            if (!foundProperty && propertyType.TrimmingBehavior <= PropertySearchTrimmingBehavior.CreatesSiblingPropertiesInSameFile)
            {
                if (property.TryEvaluateDefaultValue(false, ref ctx, out IValue? defaultValue, out _))
                {
                    _values![index] = new DatObjectPropertyValue(defaultValue, property);
                    ApplySuccessfulPropertyVisit();
                    return true;
                }

                if (!HandleExcludedPropertyHasNoDefaultValue(property, ref ctx, parentDictionary))
                {
                    return false;
                }

                ApplySuccessfulPropertyVisit();
                return true;
            }

            if (propertyType.TrimmingBehavior <= PropertySearchTrimmingBehavior.CreatesSiblingPropertiesInSameFile)
            {
                // foundProperty is checked above, will always be true here
                isIncluded = true;
            }

            int startingRefCount = _referenceCount;

            _visitorValue = null;
            _visitingIndex = index;
            _parentNode = (IParentSourceNode?)propertyNode ?? parentDictionary;
            _valueNode = propertyNode?.Value;
            _visitorUseAltContext = useAltContext;
            _visitorResult = TypeParserResult.Failed;
            _visitorSpanOffset = propertySpanOffset;

            ObjectStackObjectContext visitor = this;
            propertyType.Visit(ref visitor);

            if (Context == PropertyResolutionContext.Legacy && foundProperty && _explicitlyReferencedParentNode is not false)
            {
                _parserArgs.ReferencedPropertySink?.AcceptReferencedProperty(new PropertyNodeSpan(propertyNode!, propertySpanOffset));
            }

            if (_visitorValue == null)
            {
                return false;
            }

            if (_referenceCount > startingRefCount)
            {
                isIncluded = true;
            }

            hasValue = _visitorResult
                is TypeParserResult.Successful
                or TypeParserResult.MissingIncludedDefaultValue
                or TypeParserResult.UsedIncludedDefaultValue
                or TypeParserResult.Failed;

            IValue value = _visitorValue;
            _visitorValue = null;
            _values![index] = new DatObjectPropertyValue(value, property, propertyNode);
            ApplySuccessfulPropertyVisit();
            return true;
        }
        finally
        {
            _propertyVisitedMap[index * 2 + 1] = true;
        }

        void ApplySuccessfulPropertyVisit()
        {
            _anyPassed = true;

            if (_visitorResult is TypeParserResult.UsedDefaultValue
                or TypeParserResult.MissingDefaultValue
                or TypeParserResult.UsedIncludedDefaultValue
                or TypeParserResult.MissingIncludedDefaultValue)
            {
                return;
            }

            _anyDidntUseDefaultValue = true;
        }
    }

    #region DataRef Properties

    public bool EvaluateIsIncluded(DatProperty? includedProperty, in IncludedProperty property, out bool isInconclusive)
    {
        if (includedProperty == null)
        {
            if (Context == PropertyResolutionContext.Legacy)
            {
                // not really supported?
                isInconclusive = true;
                return true;
            }

            if (_parentNode is IPropertySourceNode propNode)
            {
                isInconclusive = false;
                return !property.RequireValue || propNode.HasValue;
            }

            isInconclusive = false;
            return false;
        }

        int index = Array.IndexOf(_propertyMap, includedProperty);
        if (index < 0)
        {
            isInconclusive = false;
            return false;
        }

        if (TryVisitProperty(index, out bool isIncluded, out bool hasValue, out isInconclusive))
        {
            return isIncluded && (!property.RequireValue || hasValue);
        }

        return isIncluded && !property.RequireValue;
    }

    public bool EvaluateIsExcluded(DatProperty? includedProperty, in ExcludedProperty property, out bool isInconclusive)
    {
        if (includedProperty == null)
        {
            if (Context == PropertyResolutionContext.Legacy)
            {
                // not really supported?
                isInconclusive = true;
                return false;
            }

            isInconclusive = false;
            return _parentNode is not IPropertySourceNode;
        }

        int index = Array.IndexOf(_propertyMap, includedProperty);
        if (index < 0)
        {
            isInconclusive = false;
            return true;
        }

        TryVisitProperty(index, out bool isIncluded, out _, out isInconclusive);
        return !isIncluded;
    }

    [return: NotNullIfNotNull(nameof(includedProperty))]
    public string? EvaluateKey(DatProperty? includedProperty, in KeyProperty property, out bool isInconclusive)
    {
        isInconclusive = false;
        IPropertySourceNode? propertyNode;
        if (includedProperty == null)
        {
            if (Context == PropertyResolutionContext.Legacy)
            {
                string? baseKey = _parserArgs.BaseKey;
                if (!string.IsNullOrEmpty(baseKey) && baseKey[^1] == '_')
                    baseKey = baseKey[..^1];

                return baseKey;
            }

            propertyNode = _parserArgs.ParentNode as IPropertySourceNode;
            return propertyNode?.Key;
        }

        int index = Array.IndexOf(_propertyMap, includedProperty);
        if (index < 0)
            return includedProperty.GetFirstKey(Context.ToKeyFilter());

        if (!_propertyVisitedMap[index * 2])
        {
            if (!TryVisitProperty(index, out _, out _, out isInconclusive))
                return includedProperty.GetFirstKey(Context.ToKeyFilter());
        }

        ref DatObjectPropertyValue value = ref _values![index];

        propertyNode = value.Node as IPropertySourceNode;
        if (propertyNode == null)
            return includedProperty.GetFirstKey(Context.ToKeyFilter());

        string key = propertyNode.Key;
        if (Context == PropertyResolutionContext.Legacy
            && !string.IsNullOrEmpty(_parserArgs.BaseKey)
            && key.Length > _parserArgs.BaseKey.Length
            && key.StartsWith(_parserArgs.BaseKey, StringComparison.OrdinalIgnoreCase))
        {
            if (_parserArgs.BaseKey[^1] == '_')
                return key.Substring(_parserArgs.BaseKey.Length);

            if (key.Length > _parserArgs.BaseKey.Length + 1)
                return key.Substring(_parserArgs.BaseKey.Length + 1);
        }

        return key;
    }

    public bool TryEvaluateValueType(DatProperty? includedProperty, in ValueTypeProperty property, out SourceValueType type)
    {
        type = SourceValueType.Value;

        IPropertySourceNode? propertyNode;
        if (includedProperty == null)
        {
            if (Context == PropertyResolutionContext.Legacy)
            {
                // not really supported i guess? they'd all be values anyways.
                return false;
            }

            propertyNode = _parserArgs.ParentNode as IPropertySourceNode;
            if (propertyNode == null)
                return false;

            type = propertyNode.ValueKind;
            return true;

        }

        int index = Array.IndexOf(_propertyMap, includedProperty);
        if (index < 0)
            return false;

        if (!_propertyVisitedMap[index * 2])
        {
            if (!TryVisitProperty(index, out _, out _, out _))
                return false;
        }

        ref DatObjectPropertyValue value = ref _values![index];

        propertyNode = value.Node as IPropertySourceNode;
        if (propertyNode == null)
            return false;

        type = propertyNode.ValueKind;
        return true;
    }

    #endregion

    #region ITypeVisitor

    private int _visitingIndex;
    private IParentSourceNode? _parentNode;
    private IAnyValueSourceNode? _valueNode;
    private bool _visitorUseAltContext;
    private IValue? _visitorValue;
    private TypeParserResult _visitorResult;
    private int _visitorSpanOffset;

    public void Accept<TValue>(IType<TValue> type) where TValue : IEquatable<TValue>
    {
        int index = _visitingIndex;
        DatProperty property = _propertyMap[index];

        IReferencedPropertySink? propSink = null;
        if (Context == PropertyResolutionContext.Legacy)
        {
            propSink = this.TakeOnlyPrefix(_visitorSpanOffset, tee: _parserArgs.ReferencedPropertySink);
        }

        TypeParserArgs<TValue> parseArgs = new TypeParserArgs<TValue>
        {
            DiagnosticSink = _parserArgs.DiagnosticSink,
            ReferencedPropertySink = propSink,
            KeyFilter = Context.ToKeyFilter(),
            Property = property,
            ValueNode = _valueNode,
            ParentNode = _parentNode!,
            Type = type,
            MissingValueBehavior = TypeParserMissingValueBehavior.FallbackToDefaultValue,
            Result = TypeParserResult.Failed
        };

        ref FileEvaluationContext ctx = ref _evalContext;
        if (_visitorUseAltContext)
            ctx = ref _altEvalContext;

        if (Context == PropertyResolutionContext.Legacy)
        {
            parseArgs.BaseKey = _baseKey;
        }

        if (_propertyListBuilder != null)
        {
            _propertySpanBuffer ??= StackPool<PooledList<PropertyNodeSpan>>.Get(8);
            if (_propertySpanBufferCache != null)
            {
                _propertySpanBuffer.Push(_propertySpanBufferCache);
                _propertySpanBufferCache = null;
            }
            else
            {
                _propertySpanBuffer.Push(new PooledList<PropertyNodeSpan>(8));
            }
        }

        // note that TryParse can call this visitor again, so don't rely on any fields after this line
        bool result = type.Parser.TryParseSemanticOptional(ref parseArgs, ref ctx, out Optional<TValue> value, _propertyListBuilder != null, out FileModelValue? model);
        if (_propertyListBuilder != null && model != null)
        {
            PooledList<PropertyNodeSpan> list = _propertySpanBuffer!.Peek();
            IPropertySourceNode? propNode = _parentNode as IPropertySourceNode;
            _propertyListBuilder[index] = new FileModelProperty
            {
                Value = model,
                Position = ctx.RootPosition,
                Property = property,
                IsIncluded = propNode != null
                             || parseArgs.Result is TypeParserResult.Successful
                                                 or TypeParserResult.UsedIncludedDefaultValue
                                                 or TypeParserResult.MissingIncludedDefaultValue,
                PropertyNodes = OneOrMore<PropertyNodeSpan>.CreateUnsafe(list),
                PrimaryPropertyNode = propNode == null
                                          ? default
                                          : new PropertyNodeSpan(propNode, _visitorSpanOffset)
            };
        }

        if (_propertyListBuilder != null)
        {
            PooledList<PropertyNodeSpan> list = _propertySpanBuffer!.Pop();
            if (_propertySpanBufferCache == null || list.Capacity > _propertySpanBufferCache.Capacity)
            {
                list.Clear();
                _propertySpanBufferCache = list;
            }
        }

        if (!result)
        {
            return;
        }

        _visitorValue = type.CreateValue(value);
        _visitorResult = parseArgs.Result == TypeParserResult.Failed ? TypeParserResult.Successful : TypeParserResult.Failed;
    }

    #endregion

    private bool HandleExcludedPropertyHasNoDefaultValue(DatProperty property, ref FileEvaluationContext ctx, IDictionarySourceNode parentDictionary)
    {
        if (_parserArgs.DiagnosticSink == null
            || property.Required == null
            || !property.Required.TryEvaluateValue(out Optional<bool> isRequiredOpt, ref ctx)
            || !isRequiredOpt.Value)
        {
            return false;
        }

        // emit missing required field diagnostic
        if (Context == PropertyResolutionContext.Modern)
        {
            if (parentDictionary.Parent is IPropertySourceNode propertyNode)
                _parserArgs.DiagnosticSink.UNT2014_Object(ref _parserArgs, property.GetFirstKey(LegacyExpansionFilter.Modern), PropertyBreadcrumbs.FromNode(propertyNode).ToString());
        }
        else
        {
            _parserArgs.DiagnosticSink.UNT2014_Object(ref _parserArgs, property.GetFirstKey(LegacyExpansionFilter.Legacy), _baseKey ?? string.Empty);
        }

        return false;
    }

    private bool SetupAltContext()
    {
        ISourceFile? file = _altEvalFileType switch
        {
            SpecPropertyContext.Property => (_evalContext.File as ILocalizationSourceFile)?.Asset,
            /* SpecPropertyContext.Localization */ _ => (_evalContext.File as IAssetSourceFile)?.GetDefaultLocalizationFile(_evalContext.Services)
        };

        if (file == null)
        {
            _altEvalFileType = SpecPropertyContext.Unspecified;
            return false;
        }

        AssetDatPropertyPosition rootPosition = AssetDatPropertyPosition.Root;
        if (_altEvalFileType == SpecPropertyContext.Property && file is IAssetSourceFile asset && asset.GetAssetDataDictionary() != null)
        {
            rootPosition = AssetDatPropertyPosition.Asset;
        }

        _altEvalContext = new FileEvaluationContext(_evalContext.Services, file, rootPosition);
        return true;
    }

    internal void ApplyEvaluationContextChanges(ref FileEvaluationContext ctx, ref TypeParserArgs<DatObjectValue> args)
    {
        ctx = _evalContext;
        args = _parserArgs;
    }

    #region IReferencedPropertySink

    void IReferencedPropertySink.AcceptReferencedProperty(PropertyNodeSpan propertySpan)
    {
        IPropertySourceNode? property = propertySpan.PropertyNode;
        if (property == null)
            return;

        if (property == _parserArgs.ParentNode)
            _explicitlyReferencedParentNode = true;

        // _parserArgs.ReferencedPropertySink?.AcceptReferencedProperty(propertySpan);
        ++_referenceCount;

        if (_propertySpanBuffer is not { Count: > 0 })
            return;

        PooledList<PropertyNodeSpan> s = _propertySpanBuffer.Peek();
        s.Add(propertySpan);
    }

    void IReferencedPropertySink.AcceptDereferencedProperty(IPropertySourceNode property)
    {
        if (property == _parserArgs.ParentNode)
            _explicitlyReferencedParentNode = false;

        // _parserArgs.ReferencedPropertySink?.AcceptDereferencedProperty(property);
    }

    #endregion
}