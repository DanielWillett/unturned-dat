using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Spec;

/// <summary>
/// A type referenced by a file type.
/// </summary>
public class DatCustomType : DatTypeWithProperties,
    IType<DatObjectValue>,
    ISemanticTypeParser<DatObjectValue>,
    IDatTypeWithStringParseableType<DatObjectValue>,
    IDisposable
{
    internal readonly IParsingServices Services;
    internal bool StringParserNoFallback;
    private bool _hasStringParser;
    private PropertySearchTrimmingBehavior _trimmingBehavior = PropertySearchTrimmingBehavior.CreatesOtherPropertiesInLinkedFiles;
    private bool _hasTrimmingBehavior;

    /// <summary>
    /// <c>#Value</c> for <see cref="StringDefaultValue"/>.
    /// </summary>
    internal static readonly ThreadLocal<TypeParserArgs<DatObjectValue>> ValueParseInfo
        = new ThreadLocal<TypeParserArgs<DatObjectValue>>();

    /// <summary>
    /// The null value for this type of object.
    /// </summary>
    [field: MaybeNull]
    public IValue<DatObjectValue> Null => field ??= new NullValue<DatObjectValue>(this);
    
    /// <inheritdoc />
    public override DatSpecificationType Type => DatSpecificationType.Custom;

    /// <inheritdoc />
    private protected override string FullName => $"{Owner.TypeName.GetFullTypeName()}/{TypeName.GetFullTypeName()}";

    /// <inheritdoc />
    public ITypeParser<DatObjectValue> Parser => this;

    /// <inheritdoc />
    public override PropertySearchTrimmingBehavior TrimmingBehavior
    {
        get
        {
            if (!_hasTrimmingBehavior)
                CalculateTrimmingBehavior();

            return _trimmingBehavior;
        }
    }

    /// <inheritdoc />
    public override DatFileType Owner { get; }

    /// <summary>
    /// The default value when parsing a string, if any. 
    /// </summary>
    /// <remarks>Can use <c>#Value</c> to get the string that was given.</remarks>
    public IValue<DatObjectValue>? StringDefaultValue { get; internal set; }

    /// <inheritdoc />
    public QualifiedType StringParseableType { get; internal set; }

    internal DatCustomType(QualifiedType type, DatTypeWithProperties? baseType, JsonElement element, DatFileType file, IParsingServices services) : base(type, baseType, element)
    {
        Services = services;
        Owner = file;
    }

    /// <summary>
    /// The parser for this object type. Requires a constructor with the signature <c>ctor(DatCustomType)</c>.
    /// </summary>
    public ITypeConverter<DatObjectValue>? StringParser
    {
        get
        {
            if (_hasStringParser)
                return field;

            StringParserNoFallback = false;
            QualifiedType stringParseableType = StringParseableType;
            if (stringParseableType.IsNull)
            {
                _hasStringParser = true;
                return null;
            }

            Type? clrType = System.Type.GetType(stringParseableType.Type, throwOnError: false, ignoreCase: true);
            if (clrType == null
                || clrType.GetCustomAttribute(typeof(StringParseableTypeAttribute), false) is not StringParseableTypeAttribute attr
                || !typeof(ITypeConverter<DatObjectValue>).IsAssignableFrom(clrType)
                || clrType.GetConstructor(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance, null, [typeof(DatCustomType)], null) is not { } ctor)
            {
                _hasStringParser = true;
                Services.LoggerFactory
                    .CreateLogger(TypeName.GetFullTypeName())
                    .LogError(string.Format(Resources.Log_FailedToFindStringParseableType, stringParseableType.Type, TypeName.GetFullTypeName()));
                return null;
            }

            ITypeConverter<DatObjectValue> obj;
            try
            {
                obj = (ITypeConverter<DatObjectValue>)ctor.Invoke([this]);
            }
            catch (Exception ex)
            {
                Services.LoggerFactory
                    .CreateLogger(TypeName.GetFullTypeName())
                    .LogError(ex, string.Format(Resources.Log_FailedToFindStringParseableType, stringParseableType.Type, TypeName.GetFullTypeName()));
                _hasStringParser = true;
                return null;
            }

            ITypeConverter<DatObjectValue>? otherVal = Interlocked.CompareExchange(ref field, obj, null);
            if (otherVal != null && obj is IDisposable disp)
            {
                disp.Dispose();
            }

            _hasStringParser = true;
            StringParserNoFallback = attr.PreventReadFallback;
            return field;
        }
    }

    /// <inheritdoc />
    public IValue<DatObjectValue> CreateValue(Optional<DatObjectValue> value)
    {
        return value.HasValue ? value.Value : Null;
    }

    /// <inheritdoc />
    public bool TryParse(ref TypeParserArgs<DatObjectValue> args, ref FileEvaluationContext ctx, out Optional<DatObjectValue> value)
    {
        ReadResult result = default;
        CreateModelOrGetValue(ref args, ref ctx, ref result);
        value = result.Value;
        return result.Success;
    }

    /// <inheritdoc />
    public FileModelValue TryParseSemantic(ref TypeParserArgs<DatObjectValue> args, ref FileEvaluationContext ctx, out Optional<DatObjectValue> value)
    {
        ReadResult r = default;
        r.ReadModel = true;
        CreateModelOrGetValue(ref args, ref ctx, ref r);
        value = r.Value;
        return r.Model ?? new FileModelObjectValue
        {
            Context = args.KeyFilter == LegacyExpansionFilter.Legacy ? PropertyResolutionContext.Legacy : PropertyResolutionContext.Modern,
            Type = this,
            Properties = ImmutableArray<FileModelProperty?>.Empty,
            IsIncluded = false,
            ValueNode = null,
            Location = SpecPropertyContext.Unspecified,
            Result = TypeParserResult.Failed,
            Value = null
        };
    }

    internal struct ReadResult
    {
        public FileModelValue? Model;
        public Optional<DatObjectValue> Value;
        public bool Success;
        public bool ReadModel;
    }

    private void GetFailedValue(ref TypeParserArgs<DatObjectValue> args, ref ReadResult result)
    {
        if (!result.ReadModel)
            return;

        result.Model = new FileModelObjectValue
        {
            Value = null,
            Result = args.Result == TypeParserResult.Successful ? TypeParserResult.Failed : args.Result,
            Context = PropertyResolutionContext.Modern,
            Properties = ImmutableArray<FileModelProperty?>.Empty,
            Type = this,
            ValueNode = null,
            IsIncluded = false,
            Location = args.Property?.Context ?? SpecPropertyContext.Unspecified
        };
    }

    private void CreateModelOrGetValue(ref TypeParserArgs<DatObjectValue> args, ref FileEvaluationContext ctx, ref ReadResult result)
    {
        ObjectStackObjectContext context;
        switch (args.ValueNode)
        {
            default:
                if (args.KeyFilter != LegacyExpansionFilter.Modern)
                {
                    ReadLegacyObject(ref args, ref ctx, ref result);
                    return;
                }

                if (args.MissingValueBehavior != TypeParserMissingValueBehavior.FallbackToDefaultValue)
                {
                    args.DiagnosticSink?.UNT2004_NoDictionary(ref args, args.ParentNode);

                }
                else
                {
                    context = new ObjectStackObjectContext(
                        PropertyResolutionContext.Modern, this, ref ctx, ref args, ObjectStackObjectContext.ObjectContextType.DefaultValue
                    );
                    DatObjectStack.Push(context);

                    Optional<DatObjectValue> objValue;

                    try
                    {
                        if (args.Property == null
                            || !args.Property.TryEvaluateDefaultValue(args.ParentNode is IPropertySourceNode, ref ctx, out objValue, out args.Result)
                            || !objValue.HasValue)
                        {
                            return;
                        }
                    }
                    finally
                    {
                        DatObjectStack.Pop();
                    }

                    result.Value = objValue;
                    result.Success = true;

                    if (result.ReadModel)
                    {
                        result.Model = new FileModelNonSemanticValue
                        {
                            Value = objValue.Value,
                            Result = args.Result,
                            Type = this,
                            ValueNode = null,
                            IsIncluded = false,
                            Location = args.Property?.Context ?? SpecPropertyContext.Unspecified
                        };
                    }
                }
                return;

            case IValueSourceNode valueNode:
                ITypeConverter<DatObjectValue>? stringParser = StringParser;
                if (stringParser != null)
                {
                    string value = valueNode.Value;
                    context = new ObjectStackObjectContext(
                        args.KeyFilter == LegacyExpansionFilter.Legacy ? PropertyResolutionContext.Legacy : PropertyResolutionContext.Modern,
                        this, ref ctx, ref args, ObjectStackObjectContext.ObjectContextType.StringParsableValue
                    );
                    DatObjectStack.Push(context);
                    try
                    {
                        args.CreateTypeConverterParseArgs(out TypeConverterParseArgs<DatObjectValue> parseArgs, value);
                        if (!stringParser.TryParse(value, ref parseArgs, out DatObjectValue? stringParsedValue))
                        {
                            if (args.KeyFilter == LegacyExpansionFilter.Modern)
                            {
                                args.Result = TypeParserResult.Failed;
                                args.DiagnosticSink?.UNT2004_ValueInsteadOfDictionary(ref args, valueNode, this);
                                return;
                            }

                            if (args.KeyFilter == LegacyExpansionFilter.Modern)
                            {
                                args.Result = TypeParserResult.Failed;
                                if (!args.ShouldIgnoreFailureDiagnostic)
                                    args.DiagnosticSink?.UNT2004_Generic(ref args, valueNode.Value, this);
                                return;
                            }
                        }
                        else
                        {
                            result.Value = stringParsedValue;
                            if (result.ReadModel)
                            {
                                result.Model = new FileModelNonSemanticValue
                                {
                                    ValueNode = valueNode,
                                    IsIncluded = true,
                                    Type = this,
                                    Location = SpecPropertyContext.Unspecified,
                                    Result = TypeParserResult.Successful,
                                    Value = stringParsedValue
                                };
                            }

                            args.Result = TypeParserResult.Successful;
                            result.Success = true;
                            return;
                        }
                    }
                    finally
                    {
                        DatObjectStack.Pop();
                    }
                }

                IValue<DatObjectValue>? stringDefValue = StringDefaultValue;
                if (stringDefValue != null)
                {
                    context = new ObjectStackObjectContext(
                        args.KeyFilter == LegacyExpansionFilter.Legacy ? PropertyResolutionContext.Legacy : PropertyResolutionContext.Modern,
                        this, ref ctx, ref args, ObjectStackObjectContext.ObjectContextType.StringDefaultValue
                    );
                    DatObjectStack.Push(context);
                    ValueParseInfo.Value = args;
                    try
                    {
                        if (!stringDefValue.TryEvaluateValue(out Optional<DatObjectValue> objValue, ref ctx) || !objValue.HasValue)
                        {
                            args.DiagnosticSink?.UNT2004_Generic(ref args, valueNode.Value, this);
                            goto default;
                        }

                        DatObjectValue? parsedObject = objValue.Value.TryCreateConcreteValue(ref ctx, out DatObjectValue? concreteVal) ? concreteVal : objValue.Value;

                        args.Result = TypeParserResult.Successful;
                        result.Value = parsedObject;
                        result.Success = true;
                        if (result.ReadModel)
                        {
                            result.Model = new FileModelNonSemanticValue
                            {
                                ValueNode = valueNode,
                                IsIncluded = true,
                                Type = this,
                                Location = SpecPropertyContext.Unspecified,
                                Result = TypeParserResult.Successful,
                                Value = parsedObject
                            };
                        }
                    }
                    finally
                    {
                        ValueParseInfo.Value = default;
                        DatObjectStack.Pop();
                    }
                    return;
                }

                if (args.KeyFilter == LegacyExpansionFilter.Modern)
                {
                    args.DiagnosticSink?.UNT2004_ValueInsteadOfDictionary(ref args, valueNode, this);
                    GetFailedValue(ref args, ref result);
                }
                else
                {
                    ReadLegacyObject(ref args, ref ctx, ref result);
                }

                return;

            case IListSourceNode listNode:
                if (args.KeyFilter != LegacyExpansionFilter.Legacy)
                    args.DiagnosticSink?.UNT2004_ListInsteadOfDictionary(ref args, listNode, this);
                else
                    args.DiagnosticSink?.UNT2004_Generic(ref args, $"[ n = {listNode.Count} ]", this);

                GetFailedValue(ref args, ref result);
                return;

            case IDictionarySourceNode dictNode:
                if (args.KeyFilter != LegacyExpansionFilter.Legacy)
                {
                    ReadModernObject(ref args, ref ctx, dictNode, ref result);
                }
                else if (Properties.Any(x => x.Key.Length == 0 || x.Keys.Any(k => k.Key.Length == 0 && k.Filter != LegacyExpansionFilter.Modern)))
                {
                    ReadLegacyObject(ref args, ref ctx, ref result);
                }
                else
                {
                    args.DiagnosticSink?.UNT2004_LegacyFormatExpected(ref args, dictNode);
                    GetFailedValue(ref args, ref result);
                }

                break;
        }
    }

    private void ReadModernObject(
        ref TypeParserArgs<DatObjectValue> args,
        ref FileEvaluationContext ctx,
        IDictionarySourceNode dictionary,
        ref ReadResult result
    )
    {
        FileEvaluationContext context;
        switch (dictionary.Parent)
        {
            case IPropertySourceNode property:
                if (args.Property != null)
                    ctx.CreateSubContext(out context, args.Property);
                else
                    ctx.CreateSubContext(out context, property);
                break;

            case IListSourceNode list:
                if (args.Property != null)
                    ctx.CreateSubContext(out context, args.Property, dictionary.Index);
                else
                    ctx.CreateSubContext(out context, list);
                break;

            // The default case will only happen for the root dictionary.
            // I dont think this will ever happen but should be ok if it does.

            default:
                ctx.CreateRootContext(out context);
                break;
        }

        ReadObjectIntl(ref args, ref context, ref result, PropertyResolutionContext.Modern);
    }

    private void ReadLegacyObject(
        ref TypeParserArgs<DatObjectValue> args,
        ref FileEvaluationContext ctx,
        ref ReadResult result)
    {
        string? baseKey = args.BaseKey;

        FileModelValue? modelValue = null;

        if (baseKey == null)
        {
            if (args.ParentNode is IPropertySourceNode propertyNode)
            {
                baseKey = propertyNode.Key;
            }
            else if (args.Property == null)
            {
                return;
            }
            else
            {
                ImmutableArray<DatPropertyKey> keys = args.Property.Keys;
                if (keys.IsDefaultOrEmpty)
                {
                    baseKey = args.Property.Key;
                }
                else
                {
                    bool didReset = false;
                    IDiagnosticSink? diagSink = args.DiagnosticSink;
                    IReferencedPropertySink? propSink = args.ReferencedPropertySink;
                    TypeParserMissingValueBehavior behavior = args.MissingValueBehavior;
                    try
                    {
                        foreach (DatPropertyKey key in keys)
                        {
                            if (!key.IsValidCandidate(ref ctx))
                                continue;

                            if (baseKey == null)
                            {
                                baseKey = key.Key;
                                continue;
                            }

                            args.DiagnosticSink = null;
                            args.ReferencedPropertySink = null;
                            args.MissingValueBehavior = TypeParserMissingValueBehavior.ErrorIfValueOrPropertyNotProvided;
                            didReset = true;
                            ReadResult r = default;
                            r.ReadModel = false;
                            ReadObjectIntl(ref args, ref ctx, ref r, PropertyResolutionContext.Legacy, key.Key);
                            if (!r.Success)
                                continue;

                            if (diagSink == null && propSink == null)
                            {
                                result = r;
                                return;
                            }

                            modelValue = r.Model;
                            baseKey = key.Key;
                            break;
                        }
                    }
                    finally
                    {
                        if (didReset)
                        {
                            args.DiagnosticSink = diagSink;
                            args.ReferencedPropertySink = propSink;
                            args.MissingValueBehavior = behavior;
                        }
                    }
                }
            }
        }

        if (modelValue != null)
        {
            result.ReadModel = false;
        }

        ReadObjectIntl(ref args, ref ctx, ref result, PropertyResolutionContext.Legacy, baseKey);

        if (modelValue != null)
        {
            result.ReadModel = true;
            result.Model = modelValue;
        }
    }

    private void ReadObjectIntl(
        ref TypeParserArgs<DatObjectValue> args,
        ref FileEvaluationContext ctx,
        ref ReadResult result,
        PropertyResolutionContext context,
        string? baseKey = null
    )
    {
        DatCustomType type = ResolveSubType(ref ctx, baseKey);

        ObjectStackObjectContext objectContext = new ObjectStackObjectContext(
            context,
            type,
            ref ctx,
            ref args,
            ObjectStackObjectContext.ObjectContextType.Object
        );

        DatObjectStack.Push(objectContext);
        try
        {
            objectContext.ParseObjectIntl(ref result);
            objectContext.ApplyEvaluationContextChanges(ref ctx, ref args);
        }
        finally
        {
            DatObjectStack.Pop();
        }
    }

    // check for subtype switch used in rewards and conditions
    internal DatCustomType ResolveSubType(ref FileEvaluationContext context, string? baseKey = null)
    {
        DatProperty? subtypeSwitchProperty = SubtypeSwitch;
        if (subtypeSwitchProperty == null)
            return this;

        DatTypeWithProperties type = this;
        if (subtypeSwitchProperty.SubtypeSwitchPropertyName != null
            && subtypeSwitchProperty.TryGetValue(
                ref context,
                out IValue? propertyValue,
                out _,
                null,
                null,
                TypeParserMissingValueBehavior.FallbackToDefaultValue,
                baseKey)
            && propertyValue is DatEnumValue enumValue
            && enumValue.DataRoot.TryGetProperty(subtypeSwitchProperty.SubtypeSwitchPropertyName, out JsonElement element) && element.ValueKind == JsonValueKind.String
           )
        {
            QualifiedType subType = new QualifiedType(element.GetString());

            if (context.Services.Database.TryFindType(subType, out DatType? t, this) && t is DatTypeWithProperties propType)
            {
                type = propType;
            }
        }

        return type as DatCustomType ?? this;
    }

    public override void Visit<TVisitor>(ref TVisitor visitor)
    {
        visitor.Accept(this);
    }

    #region JSON

    /// <inheritdoc />
    public bool TryReadValueFromJson<TDataRefReadContext>(in JsonElement json,
        out Optional<DatObjectValue> value,
        IType<DatObjectValue> valueType,
        IDatSpecificationReadContext readContext,
        ref TDataRefReadContext dataRefContext) where TDataRefReadContext : IDataRefReadContext?
    {
        if (!StringParseableType.IsNull && StringParser is { } stringParser)
        {
            TypeConverterParseArgs<DatObjectValue> parseArgs = new TypeConverterParseArgs<DatObjectValue>(this);
            if (stringParser.TryReadJson(in json, out value, ref parseArgs))
                return true;
        }

        if (json.ValueKind == JsonValueKind.Null)
        {
            value = Optional<DatObjectValue>.Null;
            return true;
        }

        if (json.ValueKind != JsonValueKind.Object)
        {
            value = Optional<DatObjectValue>.Null;
            return false;
        }

        int capacity = Properties.Length;

        IDatTypeWithLocalizationProperties? assetType = this as IDatTypeWithLocalizationProperties;
        if (assetType != null
            && json.TryGetProperty("$udat-localization"u8, out JsonElement localizationProperties)
            && localizationProperties.ValueKind == JsonValueKind.Object)
        {
            capacity += assetType.LocalizationProperties.Length;
        }
        else
        {
            localizationProperties = default;
        }

        ImmutableArray<DatObjectPropertyValue>.Builder propertyArrayBuilder = ImmutableArray.CreateBuilder<DatObjectPropertyValue>(capacity);

        value = Optional<DatObjectValue>.Null;
        if (!TryReadAllProperties(Properties, PropertiesBuilder, in json, propertyArrayBuilder, ref dataRefContext))
        {
            return false;
        }

        if (localizationProperties.ValueKind == JsonValueKind.Object
            && !TryReadAllProperties(assetType!.LocalizationProperties, assetType!.LocalizationPropertiesBuilder, in localizationProperties, propertyArrayBuilder, ref dataRefContext))
        {
            return false;
        }

        value = new Optional<DatObjectValue>(new DatObjectValue(this, propertyArrayBuilder.MoveToImmutableOrCopy()));
        return true;
    }

    private bool TryReadAllProperties<TDataRefReadContext>(
        ImmutableArray<DatProperty> properties,
        ImmutableArray<DatProperty>.Builder? propertiesBuilder,
        in JsonElement root,
        ImmutableArray<DatObjectPropertyValue>.Builder propertyArrayBuilder,
        ref TDataRefReadContext dataRefContext
    ) where TDataRefReadContext : IDataRefReadContext?
    {
        foreach (DatProperty property in (IEnumerable<DatProperty>?)propertiesBuilder ?? properties)
        {
            if (!root.TryGetProperty(property.Key, out JsonElement element))
                continue;

            IValue? value;
            if (!property.Type.TryGetConcreteType(out IType? type))
            {
                if (typeof(TDataRefReadContext) == typeof(DataRefs.NilDataRefContext)
                    || dataRefContext == null)
                {
                    value = new UnresolvedNonConcreteTypeObjectPropertyValue(element, property.Type, property);
                }
                else
                {
                    value = new UnresolvedNonConcreteTypeObjectPropertyValue<TDataRefReadContext>(element, property.Type, property, dataRefContext);
                }
            }
            else
            {
                value = Value.TryReadValueFromJson(in element, ValueReadOptions.Default, type, Services, property, ref dataRefContext);
                if (value == null)
                    return false;
            }

            propertyArrayBuilder.Add(new DatObjectPropertyValue(value, property));
        }

        return true;
    }

    /// <inheritdoc />
    public void WriteValueToJson(Utf8JsonWriter writer, DatObjectValue value, IType<DatObjectValue> valueType, JsonSerializerOptions options)
    {
        writer.WriteStartObject();

        writer.WriteString("$udat-type"u8, TypeName.Type);

        bool mayHaveLocals = value.Type is DatCustomAssetType;

        ImmutableArray<DatObjectPropertyValue> properties = value.Properties;
        foreach (DatObjectPropertyValue val in properties)
        {
            if (mayHaveLocals && val.Property.Context != SpecPropertyContext.Property)
                continue;

            writer.WritePropertyName(val.Property.Key);
            val.Value.WriteToJson(writer, options);
        }

        if (mayHaveLocals)
        {
            bool any = false;
            foreach (DatObjectPropertyValue val in properties)
            {
                if (val.Property.Context == SpecPropertyContext.Localization)
                    continue;

                if (!any)
                {
                    any = true;
                    writer.WriteStartObject("$udat-localization");
                }
                writer.WritePropertyName(val.Property.Key);
                val.Value.WriteToJson(writer, options);
            }

            if (any)
                writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    #endregion

    private void CalculateTrimmingBehavior()
    {
        if (this is DatCustomAssetType assetType && assetType.LocalizationProperties.Length > 0)
        {
            _trimmingBehavior = PropertySearchTrimmingBehavior.CreatesOtherPropertiesInLinkedFiles;
            _hasTrimmingBehavior = true;
            return;
        }

        if (PropertiesBuilder != null)
        {
            return;
        }

        PropertySearchTrimmingBehavior behavior = PropertySearchTrimmingBehavior.CreatesOtherPropertiesInSameFileAtSameLevel;
        foreach (DatProperty property in Properties)
        {
            behavior = TypeOfType.MergeTrimmingBehavior(behavior, property.Type.TrimmingBehavior);
        }

        _trimmingBehavior = behavior;
        _hasTrimmingBehavior = true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_hasStringParser && StringParser is IDisposable disp)
            disp.Dispose();
    }

    private class UnresolvedNonConcreteTypeObjectPropertyValue : IValue
    {
        protected readonly JsonElement Element;
        protected readonly IPropertyType PropertyType;
        protected readonly DatProperty Owner;

        public UnresolvedNonConcreteTypeObjectPropertyValue(JsonElement element, IPropertyType propertyType, DatProperty owner)
        {
            Element = element;
            PropertyType = propertyType;
            Owner = owner;
        }

        public virtual bool VisitValueUnsafe<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
            where TVisitor : IValueVisitor
#if __USE_REF_STRUCTS
            , allows ref struct
#endif
        {
            IValue? value = Value.TryReadValueFromJson(in Element, ValueReadOptions.Default, PropertyType, ctx.Services, Owner);
            return value != null && value.VisitValueUnsafe(ref visitor, ref ctx);
        }

        bool IValue.IsNull => false;

        public bool TryCreateConcreteValue(ref FileEvaluationContext ctx, [NotNullWhen(true)] out IValue? value)
        {
            IValue? v = Value.TryReadValueFromJson(in Element, ValueReadOptions.Default, PropertyType, ctx.Services, Owner);
            if (v != null)
            {
                return v.TryCreateConcreteValue(ref ctx, out value);
            }

            value = null;
            return false;
        }

        void IValue.WriteToJson(Utf8JsonWriter writer, JsonSerializerOptions options) => Element.WriteTo(writer);
        bool IEquatable<IValue?>.Equals(IValue? other) => (object)this == other;
        bool IValue.VisitConcreteValueUnsafe<TVisitor>(ref TVisitor visitor) => false;
    }

    private class UnresolvedNonConcreteTypeObjectPropertyValue<TDataRefReadContext> : UnresolvedNonConcreteTypeObjectPropertyValue
        where TDataRefReadContext : IDataRefReadContext?
    {
        private readonly TDataRefReadContext _context;

        public UnresolvedNonConcreteTypeObjectPropertyValue(
            JsonElement element,
            IPropertyType propertyType,
            DatProperty owner,
            TDataRefReadContext context
        ) : base(element, propertyType, owner)
        {
            _context = context;
        }

        public override bool VisitValueUnsafe<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
        {
            TDataRefReadContext context = _context;
            IValue? value = Value.TryReadValueFromJson(in Element, ValueReadOptions.Default, PropertyType, ctx.Services, Owner, ref context);
            return value != null && value.VisitValueUnsafe(ref visitor, ref ctx);
        }
    }
}

/// <summary>
/// A type referenced by an asset file type.
/// </summary>
public class DatCustomAssetType : DatCustomType, IDatTypeWithLocalizationProperties, IDatTypeWithBundleAssets
{
    internal ImmutableArray<DatProperty>.Builder? LocalizationPropertiesBuilder { get; set; }

    internal ImmutableArray<DatBundleAsset>.Builder? BundleAssetsBuilder { get; set; }

    /// <inheritdoc />
    public override DatSpecificationType Type => DatSpecificationType.CustomAsset;

    /// <inheritdoc />
    public ImmutableArray<DatProperty> LocalizationProperties { get; internal set; }

    /// <inheritdoc />
    public ImmutableArray<DatBundleAsset> BundleAssets { get; internal set; }

    internal DatCustomAssetType(QualifiedType type, DatTypeWithProperties? baseType, JsonElement element, DatAssetFileType file, IParsingServices services)
        : base(type, baseType, element, file, services)
    {
        LocalizationProperties = ImmutableArray<DatProperty>.Empty;
        BundleAssets = ImmutableArray<DatBundleAsset>.Empty;
    }

    ImmutableArray<DatProperty>.Builder? IDatTypeWithLocalizationProperties.LocalizationPropertiesBuilder
        => LocalizationPropertiesBuilder;

    ImmutableArray<DatBundleAsset>.Builder? IDatTypeWithBundleAssets.BundleAssetsBuilder
        => BundleAssetsBuilder;
}