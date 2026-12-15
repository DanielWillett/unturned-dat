using Microsoft.Extensions.Logging;
using System;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Spec;

/// <summary>
/// A type referenced by a file type.
/// </summary>
public class DatCustomType : DatTypeWithProperties, IType<DatObjectValue>, IContextualTypeParser<DatObjectValue>, IDatTypeWithStringParseableType<DatObjectValue>, IDisposable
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
        TryParseVisitor v = default;
        VisitContext(ref args, ref ctx, ref v);
        value = v.Value;
        return v.Result;
    }

    private struct TryParseVisitor : IContextualTypeParserVisitor<DatObjectValue>
    {
        public Optional<DatObjectValue> Value;
        public bool Result;
        public void Accept(ref TypeParserArgs<DatObjectValue> args, ref FileEvaluationContext ctx, ObjectStackContext? stackContext)
        {
            ObjectStackObjectContext context = (ObjectStackObjectContext)stackContext!;
            Result = context.TryParse(out DatObjectValue? parsedObject);
            context.ApplyEvaluationContextChanges(ref ctx, ref args);
            Value = Result ? new Optional<DatObjectValue>(parsedObject) : Optional<DatObjectValue>.Null;
        }
    }

    /// <inheritdoc />
    public bool VisitContext<TVisitor>(ref TypeParserArgs<DatObjectValue> args, ref FileEvaluationContext ctx, ref TVisitor visitor)
        where TVisitor : IContextualTypeParserVisitor<DatObjectValue>
#if NET9_0_OR_GREATER
        , allows ref struct
#endif
    {
        ObjectStackObjectContext context;
        switch (args.ValueNode)
        {
            default:
                if (args.KeyFilter != LegacyExpansionFilter.Modern)
                    return TryVisitLegacyObjectContext(ref args, ref ctx, ref visitor);

                if (args.MissingValueBehavior != TypeParserMissingValueBehavior.FallbackToDefaultValue)
                {
                    context = new ObjectStackObjectContext(
                        PropertyResolutionContext.Modern, this, ref ctx, ref args, ObjectStackObjectContext.ObjectContextType.NoValueGiven
                    );
                }
                else
                {
                    context = new ObjectStackObjectContext(
                        PropertyResolutionContext.Modern, this, ref ctx, ref args, ObjectStackObjectContext.ObjectContextType.DefaultValue
                    );
                }

                return VisitWithContext(context, ref args, ref ctx, ref visitor);


            case IValueSourceNode:
                if (StringParser != null)
                {
                    context = new ObjectStackObjectContext(
                        args.KeyFilter == LegacyExpansionFilter.Legacy ? PropertyResolutionContext.Legacy : PropertyResolutionContext.Modern,
                        this, ref ctx, ref args, ObjectStackObjectContext.ObjectContextType.StringParsableValue
                    );

                    TypeParserResult oldResult = args.Result;
                    args.Result = (TypeParserResult)(-1);
                    bool s = VisitWithContext(context, ref args, ref ctx, ref visitor);
                    if (args.Result != (TypeParserResult)(-1))
                    {
                        return s;
                    }

                    args.Result = oldResult;
                }

                if (StringDefaultValue != null)
                {
                    ValueParseInfo.Value = args;
                    try
                    {
                        context = new ObjectStackObjectContext(
                            args.KeyFilter == LegacyExpansionFilter.Legacy ? PropertyResolutionContext.Legacy : PropertyResolutionContext.Modern,
                            this, ref ctx, ref args, ObjectStackObjectContext.ObjectContextType.StringDefaultValue
                        );
                        return VisitWithContext(context, ref args, ref ctx, ref visitor);
                    }
                    finally
                    {
                        ValueParseInfo.Value = default;
                    }
                }

                if (args.KeyFilter == LegacyExpansionFilter.Modern)
                {
                    context = new ObjectStackObjectContext(
                        PropertyResolutionContext.Modern, this, ref ctx, ref args, ObjectStackObjectContext.ObjectContextType.UnexpectedValueNode
                    );
                    return VisitWithContext(context, ref args, ref ctx, ref visitor);
                }

                return TryVisitLegacyObjectContext(ref args, ref ctx, ref visitor);

            case IListSourceNode:
                context = new ObjectStackObjectContext(
                    args.KeyFilter == LegacyExpansionFilter.Legacy ? PropertyResolutionContext.Legacy : PropertyResolutionContext.Modern,
                    this, ref ctx, ref args, ObjectStackObjectContext.ObjectContextType.UnexpectedListNode
                );
                return VisitWithContext(context, ref args, ref ctx, ref visitor);

            case IDictionarySourceNode dictNode:
                if (args.KeyFilter != LegacyExpansionFilter.Legacy)
                {
                    return TryVisitModernObjectContext(ref args, ref ctx, dictNode, ref visitor);
                }

                context = new ObjectStackObjectContext(
                    PropertyResolutionContext.Legacy, this, ref ctx, ref args, ObjectStackObjectContext.ObjectContextType.UnexpectedDictionaryNode
                );
                return VisitWithContext(context, ref args, ref ctx, ref visitor);
        }
    }

    private bool TryVisitModernObjectContext<TVisitor>(
        ref TypeParserArgs<DatObjectValue> args,
        ref FileEvaluationContext ctx,
        IDictionarySourceNode dictionary,
        ref TVisitor visitor
    ) where TVisitor : IContextualTypeParserVisitor<DatObjectValue>
#if NET9_0_OR_GREATER
        , allows ref struct
#endif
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

        DatCustomType type = ResolveSubType(ref context);

        ObjectStackObjectContext objectContext = new ObjectStackObjectContext(
            PropertyResolutionContext.Modern,
            type,
            ref context,
            ref args,
            ObjectStackObjectContext.ObjectContextType.Object
        );

        return VisitWithContext(objectContext, ref args, ref context, ref visitor);
    }

    private bool TryVisitLegacyObjectContext<TVisitor>(
        ref TypeParserArgs<DatObjectValue> args,
        ref FileEvaluationContext ctx,
        ref TVisitor visitor
    ) where TVisitor : IContextualTypeParserVisitor<DatObjectValue>
#if NET9_0_OR_GREATER
        , allows ref struct
#endif
    {
        if (!args.TryGetBaseKey(out string? baseKey))
        {
            return false;
        }

        DatCustomType type = ResolveSubType(ref ctx, baseKey);

        ObjectStackObjectContext objectContext = new ObjectStackObjectContext(
            PropertyResolutionContext.Legacy,
            type,
            ref ctx,
            ref args,
            ObjectStackObjectContext.ObjectContextType.Object
        );
        return VisitWithContext(objectContext, ref args, ref ctx, ref visitor);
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

    private static bool VisitWithContext<TVisitor>(
        ObjectStackObjectContext context,
        ref TypeParserArgs<DatObjectValue> args,
        ref FileEvaluationContext ctx,
        ref TVisitor visitor
    ) where TVisitor : IContextualTypeParserVisitor<DatObjectValue>
#if NET9_0_OR_GREATER
        , allows ref struct
#endif
    {
        DatObjectStack.Push(context);
        try
        {
            visitor.Accept(ref args, ref ctx, context);
            return true;
        }
        finally
        {
            DatObjectStack.Pop();
        }
    }

    public override void Visit<TVisitor>(ref TVisitor visitor)
    {
        visitor.Accept(this);
    }

    #region JSON

    /// <inheritdoc />
    public bool TryReadValueFromJson<TDataRefReadContext>(
        in JsonElement json,
        out Optional<DatObjectValue> value,
        IType<DatObjectValue> valueType,
        ref TDataRefReadContext dataRefContext
    ) where TDataRefReadContext : IDataRefReadContext?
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

        DatCustomAssetType? assetType = this as DatCustomAssetType;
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
        if (!TryReadAllProperties(Properties, in json, propertyArrayBuilder, ref dataRefContext))
        {
            return false;
        }

        if (localizationProperties.ValueKind == JsonValueKind.Object
            && !TryReadAllProperties(assetType!.LocalizationProperties, in localizationProperties, propertyArrayBuilder, ref dataRefContext))
        {
            return false;
        }

        value = new Optional<DatObjectValue>(new DatObjectValue(this, propertyArrayBuilder.MoveToImmutableOrCopy()));
        return true;
    }

    private bool TryReadAllProperties<TDataRefReadContext>(
        ImmutableArray<DatProperty> properties,
        in JsonElement root,
        ImmutableArray<DatObjectPropertyValue>.Builder propertyArrayBuilder,
        ref TDataRefReadContext dataRefContext
    ) where TDataRefReadContext : IDataRefReadContext?
    {
        foreach (DatProperty property in properties)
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

        public virtual bool VisitValue<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
            where TVisitor : IValueVisitor
#if NET9_0_OR_GREATER
            , allows ref struct
#endif
        {
            IValue? value = Value.TryReadValueFromJson(in Element, ValueReadOptions.Default, PropertyType, ctx.Services, Owner);
            return value != null && value.VisitValue(ref visitor, ref ctx);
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
        bool IValue.VisitConcreteValue<TVisitor>(ref TVisitor visitor) => false;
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

        public override bool VisitValue<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
        {
            TDataRefReadContext context = _context;
            IValue? value = Value.TryReadValueFromJson(in Element, ValueReadOptions.Default, PropertyType, ctx.Services, Owner, ref context);
            return value != null && value.VisitValue(ref visitor, ref ctx);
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