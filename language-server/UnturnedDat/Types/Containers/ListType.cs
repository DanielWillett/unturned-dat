using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Types;

/// <summary>
/// Factory class for the <see cref="ListType{TCountType,TElementType}"/> type.
/// </summary>
public sealed class ListType : ITypeFactory
{
    public const string TypeId = "List";

    /// <summary>
    /// Factory used to create <see cref="ListType{TCountType,TElementType}"/> values from JSON.
    /// </summary>
    public static ITypeFactory Factory { get; } = new ListType();

    private ListType() { }
    static ListType() { }

    /// <summary>
    /// Create a new list type.
    /// </summary>
    /// <typeparam name="TElementType">The type of values to read from the elements of the list.</typeparam>
    /// <typeparam name="TCountType">The data-type of the count of the list.</typeparam>
    /// <param name="args">Parameters for how the list should be parsed.</param>
    /// <param name="subType">The element type of the list.</param>
    public static ListType<TCountType, TElementType> Create<TCountType, TElementType>(
        in ListTypeArgs<TCountType, TElementType> args,
        IType<TElementType> subType)
        where TElementType : IEquatable<TElementType>
        where TCountType : unmanaged, IConvertible, IComparable<TCountType>, IEquatable<TCountType>
    {
        return new ListType<TCountType, TElementType>(in args, subType);
    }

    /// <summary>
    /// Create a new list type that uses an integer as the count type.
    /// </summary>
    /// <typeparam name="TElementType">The type of values to read from the elements of the list.</typeparam>
    /// <param name="args">Parameters for how the list should be parsed.</param>
    /// <param name="subType">The element type of the list.</param>
    public static ListType<int, TElementType> Create<TElementType>(
        in ListTypeArgs<int, TElementType> args,
        IType<TElementType> subType)
        where TElementType : IEquatable<TElementType>
    {
        return new ListType<int, TElementType>(in args, subType);
    }

    /// <summary>
    /// Create a new list type that parses a modern list syntax with no special rules.
    /// </summary>
    /// <typeparam name="TElementType">The type of values to read from the elements of the list.</typeparam>
    /// <param name="subType">The element type of the list.</param>
    public static ListType<int, TElementType> Create<TElementType>(IType<TElementType> subType)
        where TElementType : IEquatable<TElementType>
    {
        return new ListType<int, TElementType>(subType);
    }

    IType ITypeFactory.CreateType(in JsonElement typeDefinition, string typeId, IDatSpecificationReadContext spec, DatProperty owner, string context)
    {
        ElementTypeVisitor v;
        v.Result = null;
        v.Spec = spec;
        v.Owner = owner;
        v.Context = context;
        v.Json = typeDefinition;
        if (typeDefinition.TryGetProperty("ElementType"u8, out JsonElement element) && element.ValueKind != JsonValueKind.Null)
        {
            IType elementType = spec.ReadType(in element, owner, context);
            elementType.Visit(ref v);
        }
        else
        {
            throw new JsonException(
                string.Format(
                    Resources.JsonException_RequiredTypePropertyMissing,
                    "ElementType",
                    "List",
                    context.Length != 0 ? $"{owner.FullName}.{context}" : owner.FullName
                )
            );
        }

        return v.Result ?? throw new JsonException(
            string.Format(
                Resources.JsonException_FailedToParseValue,
                "IType<> (invalid type)",
                context.Length != 0 ? $"{owner.FullName}.{context}" : $"{owner.FullName}"
            )
        );
    }

    private struct ElementTypeVisitor : ITypeVisitor
    {
        public IType? Result;
        public JsonElement Json;
        public IDatSpecificationReadContext Spec;
        public DatProperty Owner;
        public string Context;

        public void Accept<TElementType>(IType<TElementType> type) where TElementType : IEquatable<TElementType>
        {
            CountTypeVisitor<TElementType> v;
            v.Result = null;
            v.Spec = Spec;
            v.Owner = Owner;
            v.Context = Context;
            v.Json = Json;
            v.SubType = type;
            if (Json.TryGetProperty("CountType"u8, out JsonElement element) && element.ValueKind != JsonValueKind.Null)
            {
                IType countType = Spec.ReadType(in element, Owner, Context);
                countType.Visit(ref v);
            }
            else
            {
                v.Accept(Int32Type.Instance);
            }

            Result = v.Result;
        }
    }
    private struct CountTypeVisitor<TElementType> : ITypeVisitor where TElementType : IEquatable<TElementType>
    {
        public IType? Result;
        public JsonElement Json;
        public IDatSpecificationReadContext Spec;
        public DatProperty Owner;
        public IType<TElementType> SubType;
        public string Context;

        public void Accept<TCountType>(IType<TCountType> type) where TCountType : IEquatable<TCountType>
        {
            ListMode mode = ListMode.ModernList;

            if (Json.TryGetProperty("Mode"u8, out JsonElement element) && element.ValueKind != JsonValueKind.Null)
            {
                if (!Enum.TryParse(element.GetString(), out mode) || (mode & (ListMode.Modern | ListMode.Legacy)) == 0)
                {
                    throw new JsonException(
                        string.Format(
                            Resources.JsonException_FailedToParseEnum,
                            nameof(ListMode),
                            element.GetString(),
                            Context.Length != 0 ? $"{Owner.FullName}.{Context}.Mode" : $"{Owner.FullName}.Mode"
                        )
                    );
                }
            }

            SpecPropertyContext elementContext = SpecPropertyContext.Unspecified;
            if (Json.TryGetProperty("ElementContext"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                if (!Enum.TryParse(element.GetString(), out elementContext) || (elementContext != SpecPropertyContext.Unspecified && (mode & ListMode.Legacy) == 0))
                {
                    throw new JsonException(
                        string.Format(
                            Resources.JsonException_FailedToParseEnum,
                            nameof(SpecPropertyContext),
                            element.GetString(),
                            Context.Length != 0 ? $"{Owner.FullName}.{Context}.ElementContext" : $"{Owner.FullName}.ElementContext"
                        )
                    );
                }
            }


            Optional<TCountType> minValue = Optional<TCountType>.Null, maxValue = Optional<TCountType>.Null;
            if (Json.TryGetProperty("MinimumCount"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                TypeConverterParseArgs<TCountType> parseArgs = new TypeConverterParseArgs<TCountType>(type);
                if (!TypeConverters.Get<TCountType>().TryReadJson(in element, out minValue, ref parseArgs))
                    throw new JsonException(string.Format(
                            Resources.JsonException_FailedToParseValue,
                            type.Id,
                            Context.Length != 0 ? $"{Owner.FullName}.{Context}.MinimumCount" : $"{Owner.FullName}.MinimumCount"
                        )
                    );
            }
            
            if (Json.TryGetProperty("MaximumCount"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                TypeConverterParseArgs<TCountType> parseArgs = new TypeConverterParseArgs<TCountType>(type);
                if (!TypeConverters.Get<TCountType>().TryReadJson(in element, out minValue, ref parseArgs))
                    throw new JsonException(string.Format(
                            Resources.JsonException_FailedToParseValue,
                            type.Id,
                            Context.Length != 0 ? $"{Owner.FullName}.{Context}.MaximumCount" : $"{Owner.FullName}.MaximumCount"
                        )
                    );
            }

            Optional<TCountType> legacyMinCount = Optional<TCountType>.Null;
            if (Json.TryGetProperty("LegacyMinimumCount"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                TypeConverterParseArgs<TCountType> parseArgs = new TypeConverterParseArgs<TCountType>(type);
                if (!TypeConverters.Get<TCountType>().TryReadJson(in element, out legacyMinCount, ref parseArgs))
                    throw new JsonException(string.Format(
                            Resources.JsonException_FailedToParseValue,
                            type.Id,
                            Context.Length != 0 ? $"{Owner.FullName}.{Context}.LegacyMinimumCount" : $"{Owner.FullName}.LegacyMinimumCount"
                        )
                    );
            }

            IValue<TElementType>? defaultValue = null, includedDefaultValue = null;

            IndexDataRefContext<TCountType> c;
            c.Target = null;
            c.IndexType = type;

            if (Json.TryGetProperty("LegacyDefaultElementTypeValue"u8, out element))
            {
                defaultValue = Spec.ReadValue(
                    in element, 
                    SubType,
                    Owner,
                    ref c,
                    Context.Length == 0 ? "LegacyDefaultElementTypeValue" : $"{Context}.LegacyDefaultElementTypeValue"
                );
            }
            if (Json.TryGetProperty("LegacyIncludedDefaultElementTypeValue"u8, out element))
            {
                includedDefaultValue = Spec.ReadValue(
                    in element,
                    SubType,
                    Owner,
                    ref c,
                    Context.Length == 0 ? "LegacyIncludedDefaultElementTypeValue" : $"{Context}.LegacyIncludedDefaultElementTypeValue"
                );
            }

            string? legacySingleKey = null, legacySingularKey = null;
            if (Json.TryGetProperty("LegacySingleKey"u8, out element) && element.ValueKind != JsonValueKind.Null)
                legacySingleKey = element.GetString();
            if (Json.TryGetProperty("LegacySingularKey"u8, out element) && element.ValueKind != JsonValueKind.Null)
                legacySingularKey = element.GetString();

            bool skipUnderscoreInLegacyKey = false, requireUniqueValues = false;
            if (Json.TryGetProperty("SkipUnderscoreInLegacyKey"u8, out element) && element.ValueKind != JsonValueKind.Null)
                skipUnderscoreInLegacyKey = element.GetBoolean();

            if (Json.TryGetProperty("RequireUniqueValues"u8, out element) && element.ValueKind != JsonValueKind.Null)
                requireUniqueValues = element.GetBoolean();

            bool legacyNoWarnOnMissingElement = false;
            if (Json.TryGetProperty("LegacyNoWarnOnMissingElement"u8, out element) && element.ValueKind != JsonValueKind.Null)
                legacyNoWarnOnMissingElement = element.GetBoolean();

            Result = new ListType<TCountType, TElementType>(new ListTypeArgs<TCountType, TElementType>
            {
                Mode = mode,
                MinimumCount = minValue,
                MaximumCount = maxValue,
                LegacyMinimumCount = legacyMinCount,
                LegacyDefaultElementTypeValue = defaultValue,
                LegacyIncludedDefaultElementTypeValue = includedDefaultValue,
                LegacySingleKey = legacySingleKey,
                LegacySingularKey = legacySingularKey,
                SkipUnderscoreInLegacyKey = skipUnderscoreInLegacyKey,
                RequireUniqueValues = requireUniqueValues,
                ElementContext = elementContext,
                LegacyNoWarnOnMissingElement = legacyNoWarnOnMissingElement
            }, SubType);
        }
    }
    private struct IndexDataRefContext<TCountType> : IDataRefReadContext, ITypeVisitor
        where TCountType : IEquatable<TCountType>
    {
        public IDataRefTarget? Target;
        public IType<TCountType> IndexType;

        public bool TryReadTarget(ReadOnlySpan<char> root, IType? type, DatProperty owner, [NotNullWhen(true)] out IDataRefTarget? target)
        {
            ReadOnlySpan<char> index = "Index";
            if (!root.Equals(index, StringComparison.OrdinalIgnoreCase))
            {
                target = null;
                return false;
            }

            if (type is IType<TCountType> valueType)
            {
                target = new IndexDataRef<TCountType>(valueType);
                return true;
            }

            type?.Visit(ref this);
            if (Target != null)
            {
                target = Target;
                return true;
            }

            target = new IndexDataRef<TCountType>(IndexType);
            return true;
        }

        public void Accept<TValue>(IType<TValue> type) where TValue : IEquatable<TValue>
        {
            Target = new IndexDataRef<TValue>(type);
        }
    }

}

/// <summary>
/// A container type which allows multiple <see cref="TElementType"/> sub-elements.
/// <para>
/// Supports the following properties:
/// <list type="bullet">
///     <item><c><see cref="IType{TElementType}"/> ElementType</c> - The type of elements in the list - required.</item>
///     <item><c><see cref="IType{TCountType}"/> CountType</c> - The type of number to parse for legacy list counts. Defaults to <see cref="Int32Type"/>.</item>
///     <item><c><see cref="ListMode"/> Mode</c> - What kinds of lists to parse (bitwise flag). Defaults to <see cref="ListMode.ModernList"/>.</item>
///     <item><c><typeparamref name="TCountType"/> MinimumCount</c> - Minimum number of items (inclusive).</item>
///     <item><c><typeparamref name="TCountType"/> MaximumCount</c> - Maximum number of items (inclusive).</item>
///     <item><c><see cref="IValue{TElementType}"/> LegacyDefaultElementTypeValue</c> - Default value for undefined legacy elements.</item>
///     <item><c><see cref="IValue{TElementType}"/> LegacyIncludedDefaultElementTypeValue</c> - Default value for legacy elements without values. Defaults to <c>LegacyDefaultElementTypeValue</c>.</item>
///     <item><c><see cref="string"/> LegacySingleKey</c> - Key for the single property when <see cref="ListMode.LegacySingle"/> is included. Defaults to <c>LegacySingularKey</c>.</item>
///     <item><c><see cref="string"/> LegacySingularKey</c> - Base key for elements in legacy lists. For example, 'Condition', for Conditions, Condition_0, etc. Defaults the the original key with the 's' at the end trimmed if it's there.</item>
///     <item><c><see cref="bool"/> SkipUnderscoreInLegacyKey</c> - Indicates that the '_' should not be used to separate <c>LegacySingularKey</c> and the index. Defaults to <see langword="false"/>.</item>
///     <item><c><see cref="bool"/> RequireUniqueValues</c> - Determines whether or not all elements in the list must be unique (or a warning is shown). Defaults to <see langword="false"/>.</item>
///     <item><c><see cref="SpecPropertyContext"/> ElementContext</c> - Determines which type of property the actual elements of the list should be in. This only works for legacy list modes. Defaults to <see cref="SpecPropertyContext.Unspecified"/>.</item>
///     <item><c><typeparamref name="TCountType"/> LegacyMinimumCount</c> - Minimum number of elements to read, even if the count isn't specified.</item>
///     <item><c><see cref="bool"/> LegacyNoWarnOnMissingElement</c> - Supresses the warning emitted when a element isn't defined. Defaults to <see langword="false"/>.</item>
/// </list>
/// </para>
/// </summary>
/// <remarks>Use the factory methods in <see cref="ListType"/> to create a list type.</remarks>
/// <typeparam name="TElementType">The type of values to read from the elements of the list.</typeparam>
/// <typeparam name="TCountType">The data-type of the count of the list.</typeparam>
public class ListType<TCountType, TElementType>
    : BaseType<EquatableArray<TElementType>,
        ListType<TCountType, TElementType>>,
        IContextualTypeParser<EquatableArray<TElementType>>,
        IReferencingType,
        IListType,
        IAutoCompleteProviderType,
        IListValueAutoCompleteProvider
    where TElementType : IEquatable<TElementType>
    where TCountType : IEquatable<TCountType>
{
    internal readonly ListTypeArgs<TCountType, TElementType> Options;
    private readonly IType<TElementType> _subType;
    private readonly ITypeConverter<TCountType>? _countConverter;
    private readonly IType<TCountType>? _countType;
    internal readonly int? MinimumCount;
    internal readonly int? MaximumCount;
    private readonly int? _legacyMinCount;

    IType IListType.ElementType => _subType;

    public IType<TElementType> ElementType => _subType;
    public IType<TCountType>? CountType => _countType;

    public override string Id => ListType.TypeId;

    public override string DisplayName { get; }

    public override ITypeParser<EquatableArray<TElementType>> Parser => this;
    public override PropertySearchTrimmingBehavior TrimmingBehavior
    {
        get
        {
            PropertySearchTrimmingBehavior behavior;
            if ((Options.Mode & ListMode.Legacy) != 0)
            {
                if (Options.ElementContext != SpecPropertyContext.Unspecified)
                    return PropertySearchTrimmingBehavior.CreatesOtherPropertiesInLinkedFiles;

                behavior = PropertySearchTrimmingBehavior.CreatesOtherPropertiesInSameFileAtSameLevel;
            }
            else
            {
                behavior = PropertySearchTrimmingBehavior.ExactPropertyOnly;
            }

            return (PropertySearchTrimmingBehavior)Math.Max((int)behavior, (int)_subType.TrimmingBehavior);
        }
    }

    /// <inheritdoc />
    public OneOrMore<IType> ReferencedTypes
    {
        get
        {
            if (field.IsNull)
            {
                field = _countType != null
                    ? new OneOrMore<IType>([ _countType, _subType ])
                    : new OneOrMore<IType>(_subType);
            }

            return field;
        }
    }

    /// <summary>
    /// Use the factory methods in <see cref="ListType"/> to create a list type.
    /// </summary>
    internal ListType(IType<TElementType> subType)
        : this(
            new ListTypeArgs<TCountType, TElementType>
            {
                Mode = ListMode.ModernList
            },
            subType
        )
    {

    }

    /// <summary>
    /// Use the factory methods in <see cref="ListType"/> to create a list type.
    /// </summary>
    internal ListType(in ListTypeArgs<TCountType, TElementType> args, IType<TElementType> subType)
    {
        Options = args;
        _subType = subType;
        DisplayName = string.Format(Resources.Type_Name_List_Generic, subType.DisplayName);

        ITypeConverter<TCountType> countConverter = TypeConverters.Get<TCountType>();
        if ((args.Mode & ListMode.Legacy) != 0)
        {
            _countType = CommonTypes.GetIntegerType<TCountType>();
            _countConverter = countConverter;
        }

        countConverter.TryConvertTo(Options.MinimumCount, out Optional<int> newMinCount);
        countConverter.TryConvertTo(Options.MaximumCount, out Optional<int> newMaxCount);
        countConverter.TryConvertTo(Options.LegacyMinimumCount, out Optional<int> legacyMinCount);
        MinimumCount = newMinCount.AsNullable();
        if (MinimumCount is <= 0)
            MinimumCount = null;

        MaximumCount = newMaxCount.AsNullable();
        if (MaximumCount is < 0)
            MaximumCount = null;

        _legacyMinCount = legacyMinCount.AsNullable();
        if (_legacyMinCount is < 1)
            _legacyMinCount = null;
    }

    #region JSON

    public override void WriteToJson(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        writer.WriteStartObject();

        WriteTypeName(writer);
        writer.WritePropertyName("ElementType"u8);
        _subType.WriteToJson(writer, options);

        if (_countType != null && !Int32Type.Instance.Equals(_countType))
        {
            writer.WritePropertyName("CountType"u8);
            _countType.WriteToJson(writer, options);
        }

        if (MinimumCount is > 0)
            writer.WriteNumber("MinimumCount"u8, MinimumCount.Value);

        if (MaximumCount is > 0)
            writer.WriteNumber("MaximumCount"u8, MaximumCount.Value);

        if (Options.Mode != ListMode.ModernList)
            writer.WriteString("Mode"u8, Options.Mode.ToString());

        if (Options.LegacySingularKey != null)
            writer.WriteString("LegacySingularKey"u8, Options.LegacySingularKey);

        if (Options.LegacySingleKey != null)
            writer.WriteString("LegacySingleKey"u8, Options.LegacySingleKey);

        if (Options.SkipUnderscoreInLegacyKey)
            writer.WriteBoolean("SkipUnderscoreInLegacyKey"u8, Options.SkipUnderscoreInLegacyKey);

        if (Options.LegacyDefaultElementTypeValue != null)
        {
            writer.WritePropertyName("LegacyDefaultElementTypeValue"u8);
            Options.LegacyDefaultElementTypeValue.WriteToJson(writer, options);
        }

        if (Options.LegacyIncludedDefaultElementTypeValue != null)
        {
            writer.WritePropertyName("LegacyIncludedDefaultElementTypeValue"u8);
            Options.LegacyIncludedDefaultElementTypeValue.WriteToJson(writer, options);
        }

        if (Options.RequireUniqueValues)
            writer.WriteBoolean("RequireUniqueValues"u8, true);

        if (Options.ElementContext != SpecPropertyContext.Unspecified)
            writer.WriteString("ElementContext"u8, Options.ElementContext.ToString());

        writer.WriteEndObject();
    }

    public bool TryReadValueFromJson<TDataRefReadContext>(
        in JsonElement json,
        out Optional<EquatableArray<TElementType>> value,
        IType<EquatableArray<TElementType>> valueType,
        ref TDataRefReadContext dataRefContext
    ) where TDataRefReadContext : IDataRefReadContext?
    {
        value = Optional<EquatableArray<TElementType>>.Null;
        switch (json.ValueKind)
        {
            case JsonValueKind.Null:
                value = EquatableArray<TElementType>.Empty;
                return true;

            case JsonValueKind.Array:
                Optional<TElementType> o;
                int len = json.GetArrayLength();
                TElementType[] arr = new TElementType[len];
                for (int i = 0; i < len; ++i)
                {
                    JsonElement element = json[i];
                    if (!_subType.Parser.TryReadValueFromJson(in element, out o, _subType, ref dataRefContext) || !o.HasValue)
                    {
                        return false;
                    }

                    arr[i] = o.Value;
                }

                value = new EquatableArray<TElementType>(arr);
                return true;

            default:
                if (!_subType.Parser.TryReadValueFromJson(in json, out o, _subType, ref dataRefContext) || !o.HasValue)
                {
                    return false;
                }
                value = new EquatableArray<TElementType>(new TElementType[] { o.Value });
                return true;
        }
    }

    public void WriteValueToJson(Utf8JsonWriter writer, EquatableArray<TElementType> value, IType<EquatableArray<TElementType>> valueType, JsonSerializerOptions options)
    {
        if (value.Array == null || value.Array.Length == 0)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();

        foreach (TElementType element in value.Array)
        {
            if (element == null)
            {
                writer.WriteNullValue();
            }
            else
            {
                _subType.Parser.WriteValueToJson(writer, element, _subType, options);
            }
        }

        writer.WriteEndArray();
    }

    #endregion

    protected override bool Equals(ListType<TCountType, TElementType> other)
    {
        return _subType.Equals(other._subType) && Options.Equals(in other.Options);
    }

    /// <inheritdoc />
    public bool VisitContext<TVisitor>(
        ref TypeParserArgs<EquatableArray<TElementType>> args,
        ref FileEvaluationContext ctx,
        ref TVisitor visitor
    ) where TVisitor : IContextualTypeParserVisitor<EquatableArray<TElementType>>
#if NET9_0_OR_GREATER
        , allows ref struct
#endif
    {
        bool legacy = (Options.Mode & ListMode.Legacy) != 0 && args.KeyFilter != LegacyExpansionFilter.Modern;
        bool modern = (Options.Mode & ListMode.Modern) != 0 && args.KeyFilter != LegacyExpansionFilter.Legacy;
        if (!modern && !legacy) modern = true;

        ObjectStackListContext<TCountType, TElementType> context;

        if (legacy && (Options.Mode & ListMode.LegacySingle) == ListMode.LegacySingle)
        {
            context = new ObjectStackListContext<TCountType, TElementType>(
                PropertyResolutionContext.Legacy, 0, 1, this, ref args, ref ctx, ObjectStackListContext.ListContextType.SingleValue
            );
            return VisitWithContext(context, ref args, ref ctx, ref visitor);
        }

        switch (args.ValueNode)
        {
            // null (no value)
            default:

                // count isn't present but count defaults to a value > 0 so the elements don't require a count
                if (legacy && (Options.Mode & ListMode.LegacyList) == ListMode.LegacyList && _legacyMinCount is > 0)
                {
                    int count = _legacyMinCount.Value;

                    IDictionarySourceNode? defaultDictionary = args.ParentNode as IDictionarySourceNode ?? (args.ParentNode as IPropertySourceNode)?.Parent as IDictionarySourceNode;
                    return TryVisitLegacyList(count, ref args, ref ctx, ref visitor, defaultDictionary);
                }

                if (args.MissingValueBehavior == TypeParserMissingValueBehavior.FallbackToDefaultValue)
                {
                    context = new ObjectStackListContext<TCountType, TElementType>(
                        args.KeyFilter.ToResolutionContext(), 0, 0, this, ref args, ref ctx, ObjectStackListContext.ListContextType.DefaultValue
                    );
                    return VisitWithContext(context, ref args, ref ctx, ref visitor);
                }

                context = new ObjectStackListContext<TCountType, TElementType>(
                    args.KeyFilter.ToResolutionContext(), 0, 0, this, ref args, ref ctx, ObjectStackListContext.ListContextType.NoValueGiven
                );
                return VisitWithContext(context, ref args, ref ctx, ref visitor);

            case IDictionarySourceNode:

                if (modern && (Options.Mode & ListMode.ModernSingle) == ListMode.ModernSingle)
                {
                    context = new ObjectStackListContext<TCountType, TElementType>(
                        PropertyResolutionContext.Modern, 0, 1, this, ref args, ref ctx, ObjectStackListContext.ListContextType.SingleValue
                    );
                    return VisitWithContext(context, ref args, ref ctx, ref visitor);
                }

                // wrong type of value
                context = new ObjectStackListContext<TCountType, TElementType>(
                    PropertyResolutionContext.Legacy, 0, 0, this, ref args, ref ctx, ObjectStackListContext.ListContextType.UnexpectedDictionaryNode
                );
                return VisitWithContext(context, ref args, ref ctx, ref visitor);

            case IListSourceNode listNode:
                if (args.KeyFilter != LegacyExpansionFilter.Modern
                    && (Options.Mode & ListMode.LegacySingle) == ListMode.LegacySingle
                    && (Options.Mode & ListMode.Modern) == 0)
                {
                    context = new ObjectStackListContext<TCountType, TElementType>(
                        PropertyResolutionContext.Modern, 0, 1, this, ref args, ref ctx, ObjectStackListContext.ListContextType.SingleValue
                    );
                    return VisitWithContext(context, ref args, ref ctx, ref visitor);
                }

                if ((Options.Mode & ListMode.ModernList) != ListMode.ModernList)
                {
                    // wrong type of value
                    context = new ObjectStackListContext<TCountType, TElementType>(
                        PropertyResolutionContext.Legacy, 0, 0, this, ref args, ref ctx, ObjectStackListContext.ListContextType.UnexpectedListNode
                    );
                    return VisitWithContext(context, ref args, ref ctx, ref visitor);
                }

                int ct = listNode.Count;
                context = new ObjectStackListContext<TCountType, TElementType>(
                    PropertyResolutionContext.Modern, -1, ct, this, ref args, ref ctx, ObjectStackListContext.ListContextType.List
                );
                return VisitWithContext(context, ref args, ref ctx, ref visitor);

            case IValueSourceNode valueNode:
                bool couldBeModernSingle = modern && (Options.Mode & ListMode.ModernSingle) == ListMode.ModernSingle && args.KeyFilter != LegacyExpansionFilter.Either;
                bool couldBeLegacyCount = legacy && (Options.Mode & ListMode.LegacyList) == ListMode.LegacyList && args.KeyFilter != LegacyExpansionFilter.Modern;
                if (!couldBeLegacyCount && !couldBeModernSingle)
                {
                    context = new ObjectStackListContext<TCountType, TElementType>(
                        PropertyResolutionContext.Legacy, 0, 0, this, ref args, ref ctx, ObjectStackListContext.ListContextType.UnexpectedValueNode
                    );
                    return VisitWithContext(context, ref args, ref ctx, ref visitor);
                }

                if (couldBeLegacyCount && _countConverter != null && _countType != null)
                {
                    args.CreateTypeConverterParseArgs(out TypeConverterParseArgs<TCountType> parseArgs, _countType, valueNode.Value);
                    bool success = _countConverter.TryParse(valueNode.Value.AsSpan(), ref parseArgs, out TCountType? countValue);
                    int count = 0;
                    if (success)
                    {
                        success = _countConverter.TryConvertTo(new Optional<TCountType>(countValue!), out Optional<int> newCount) && newCount.HasValue;
                        count = newCount.Value;
                        if (count < 0)
                        {
                            context = new ObjectStackListContext<TCountType, TElementType>(
                                PropertyResolutionContext.Legacy, 0, 0, this, ref args, ref ctx, ObjectStackListContext.ListContextType.InvalidCount
                            );
                            return VisitWithContext(context, ref args, ref ctx, ref visitor);
                        }
                    }

                    if (success)
                    {
                        IDictionarySourceNode? defaultDictionary;
                        if (args.ParentNode is not IPropertySourceNode { Parent: IDictionarySourceNode dictionary })
                        {
                            defaultDictionary = null;
                            if (!couldBeModernSingle)
                                args.DiagnosticSink?.UNT2004_Generic(ref args, valueNode.Value, _countType);
                        }
                        else
                        {
                            defaultDictionary = dictionary;
                        }

                        return TryVisitLegacyList(count, ref args, ref ctx, ref visitor, defaultDictionary);
                    }

                    if (!couldBeModernSingle)
                    {
                        context = new ObjectStackListContext<TCountType, TElementType>(
                            PropertyResolutionContext.Legacy, 0, 0, this, ref args, ref ctx, ObjectStackListContext.ListContextType.InvalidCount
                        )
                        {
                            IgnoreInvalidCountDiagnostic = parseArgs.ShouldIgnoreFailureDiagnostic
                        };
                        return VisitWithContext(context, ref args, ref ctx, ref visitor);
                    }
                }

                if (couldBeModernSingle)
                {
                    context = new ObjectStackListContext<TCountType, TElementType>(
                        PropertyResolutionContext.Modern, 0, 1, this, ref args, ref ctx, ObjectStackListContext.ListContextType.SingleValue
                    );
                    return VisitWithContext(context, ref args, ref ctx, ref visitor);
                }

                break;
        }

        args.Result = TypeParserResult.Failed;
        return false;
    }

    private bool TryVisitLegacyList<TVisitor>(
        int count,
        ref TypeParserArgs<EquatableArray<TElementType>> args,
        ref FileEvaluationContext ctx,
        ref TVisitor visitor,
        IDictionarySourceNode? defaultDictionary
    ) where TVisitor : IContextualTypeParserVisitor<EquatableArray<TElementType>>
#if NET9_0_OR_GREATER
        , allows ref struct
#endif
    {
        ObjectStackListContext<TCountType, TElementType> context = new ObjectStackListContext<TCountType, TElementType>(
            PropertyResolutionContext.Legacy, -1, count, this, ref args, ref ctx, ObjectStackListContext.ListContextType.List
        )
        {
            DefaultDictionary = defaultDictionary
        };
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

    private static bool VisitWithContext<TVisitor>(
        ObjectStackListContext<TCountType, TElementType> context,
        ref TypeParserArgs<EquatableArray<TElementType>> args,
        ref FileEvaluationContext ctx,
        ref TVisitor visitor
    ) where TVisitor : IContextualTypeParserVisitor<EquatableArray<TElementType>>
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

    public bool TryParse(
        ref TypeParserArgs<EquatableArray<TElementType>> args,
        ref FileEvaluationContext ctx,
        out Optional<EquatableArray<TElementType>> value)
    {
        TryParseVisitor v = default;
        VisitContext(ref args, ref ctx, ref v);
        value = v.Value;
        return v.Result;
    }

    private struct TryParseVisitor : IContextualTypeParserVisitor<EquatableArray<TElementType>>
    {
        public bool Result;
        public Optional<EquatableArray<TElementType>> Value;

        public void Accept(
            ref TypeParserArgs<EquatableArray<TElementType>> args,
            ref FileEvaluationContext ctx,
            ObjectStackContext? stackContext
        )
        {
            ObjectStackListContext<TCountType, TElementType> context = (ObjectStackListContext<TCountType, TElementType>)stackContext!;
            Result = context.TryParse(out TElementType[]? array);
            context.ApplyEvaluationContextChanges(ref ctx, ref args);
            Value = array == null ? Optional<EquatableArray<TElementType>>.Null : new EquatableArray<TElementType>(array);
        }
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(1745437037, _subType, Options);
    }

    public void GetListValueAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        IListSourceNode listNode,
        IValueSourceNode? existingValueNode,
        int insertIndex,
        in AutoCompleteContext keyContext)
    {
        if (_subType is not IAutoCompleteProviderType { AutoCompleteProvider: IValueAutoCompleteProvider provider })
        {
            return;
        }

        int startIndex = results.Count;
        provider.GetValueAutoCompleteCandidates(ref ctx, results, alreadyTypedPortion, existingValueNode, listNode, insertIndex, in keyContext);

        if (!Options.RequireUniqueValues)
            return;

        // remove results that already exist
        TypeParserArgs<EquatableArray<TElementType>> args = new TypeParserArgs<EquatableArray<TElementType>>()
        {
            Type = this,
            ParentNode = listNode.Parent,
            ValueNode = listNode,
            KeyFilter = LegacyExpansionFilter.Modern,
            MissingValueBehavior = TypeParserMissingValueBehavior.ErrorIfValueOrPropertyNotProvided
        };

        if (!TryParse(ref args, ref ctx, out Optional<EquatableArray<TElementType>> value) || !value.HasValue)
        {
            return;
        }

        TElementType[] array = value.Value.Array;
        if (array is not { Length: > 0 })
            return;

        for (int i = results.Count - 1; i >= startIndex; --i)
        {
            AutoCompleteResult r = results[i];
            if (!r.Value.TryGetConcreteValueAs(out Optional<TElementType> resultValue) || !resultValue.HasValue)
            {
                continue;
            }

            for (int v = 0; v < array.Length; ++v)
            {
                if (array[v].Equals(resultValue.Value))
                    goto found;
            }

            continue;

            found:
            results.RemoveAt(i);
        }
    }

    IAutoCompleteProvider? IAutoCompleteProviderType.AutoCompleteProvider => _subType is IAutoCompleteProviderType { AutoCompleteProvider: IValueAutoCompleteProvider } ? this : null;
}

/// <summary>
/// Parameters for <see cref="ListType{TCountType,TElementType}"/> types.
/// </summary>
/// <typeparam name="TElementType">The type of values to read from the elements of the list.</typeparam>
/// <typeparam name="TCountType">The data-type of the count of the list.</typeparam>
public readonly struct ListTypeArgs<TCountType, TElementType>
    where TElementType : IEquatable<TElementType>
    where TCountType : IEquatable<TCountType>
{
    /// <summary>
    /// The type of lists to parse.
    /// </summary>
    public required ListMode Mode { get; init; }

    /// <summary>
    /// Minimum number of elements in the list (inclusive).
    /// </summary>
    public Optional<TCountType> MinimumCount { get; init; }

    /// <summary>
    /// Maximum number of elements in the list (inclusive).
    /// </summary>
    public Optional<TCountType> MaximumCount { get; init; }

    /// <summary>
    /// Minimum number of elements to read, even if the count isn't specified.
    /// </summary>
    public Optional<TCountType> LegacyMinimumCount { get; init; }

    /// <summary>
    /// The key used for legacy list elements. Ex 'Condition'_0 for 'Conditions'.
    /// </summary>
    public string? LegacySingularKey { get; init; }

    /// <summary>
    /// The key used for the legacy single list. Ex 'Blade_ID' 4356 for 'Blade_IDs'. Defaults to <see cref="LegacySingularKey"/>.
    /// </summary>
    public string? LegacySingleKey { get; init; }

    /// <summary>
    /// If <see langword="true"/>, skips the '_' separator when creating legacy element keys.
    /// </summary>
    public bool SkipUnderscoreInLegacyKey { get; init; }

    /// <summary>
    /// The default value for missing legacy list elements.
    /// </summary>
    /// <remarks>Values can use the '#Index' data-ref to refer to the index of the element being filled in for.</remarks>
    public IValue<TElementType>? LegacyDefaultElementTypeValue { get; init; }

    /// <summary>
    /// The default value for legacy list elements missing a value.
    /// </summary>
    /// <remarks>Values can use the '#Index' data-ref to refer to the index of the element being filled in for.</remarks>
    public IValue<TElementType>? LegacyIncludedDefaultElementTypeValue { get; init; }

    /// <summary>
    /// Determines whether or not all elements in the list must be unique (or a warning is shown).
    /// </summary>
    public bool RequireUniqueValues { get; init; }

    /// <summary>
    /// Determines which type of property the actual elements of the list should be in. This only works for legacy list modes.
    /// </summary>
    public SpecPropertyContext ElementContext { get; init; }

    /// <summary>
    /// Supresses the warning emitted when a element isn't defined.
    /// </summary>
    public bool LegacyNoWarnOnMissingElement { get; init; }

    public bool Equals(in ListTypeArgs<TCountType, TElementType> other)
    {
        return other.Mode == Mode
               && other.RequireUniqueValues == RequireUniqueValues
               && other.ElementContext == ElementContext
               && other.LegacyNoWarnOnMissingElement == LegacyNoWarnOnMissingElement
               && string.Equals(other.LegacySingularKey, LegacySingularKey, StringComparison.OrdinalIgnoreCase)
               && string.Equals(other.LegacySingleKey, LegacySingleKey, StringComparison.OrdinalIgnoreCase)
               && MinimumCount.Equals(other.MinimumCount)
               && MaximumCount.Equals(other.MaximumCount)
               && SkipUnderscoreInLegacyKey == other.SkipUnderscoreInLegacyKey
               && (LegacyDefaultElementTypeValue?.Equals(other.LegacyDefaultElementTypeValue) ?? other.LegacyDefaultElementTypeValue == null)
               && (LegacyIncludedDefaultElementTypeValue?.Equals(other.LegacyIncludedDefaultElementTypeValue) ?? other.LegacyIncludedDefaultElementTypeValue == null)
               ;
    }

    public override int GetHashCode()
    {
        HashCode hc = new HashCode();
        hc.Add(Mode);
        hc.Add(RequireUniqueValues);
        hc.Add(ElementContext);
        hc.Add(LegacyNoWarnOnMissingElement);
        hc.Add(LegacySingularKey);
        hc.Add(LegacySingleKey);
        hc.Add(MinimumCount);
        hc.Add(MaximumCount);
        hc.Add(SkipUnderscoreInLegacyKey);
        hc.Add(LegacyDefaultElementTypeValue);
        hc.Add(LegacyIncludedDefaultElementTypeValue);
        return hc.ToHashCode();
    }
}

/// <summary>
/// Describes how <see cref="ListType{TCountType,TElementType}"/> values can be parsed.
/// </summary>
[Flags]
public enum ListMode
{
    /// <summary>
    /// Whether or not modern properties can be parsed.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Modern = 1,

    /// <summary>
    /// Whether or not legacy properties can be parsed.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Legacy = 2,
    
    /// <summary>
    /// Whether or not single legacy lists can be parsed.
    /// </summary>
    LegacySingle = 4 | Legacy,

    /// <summary>
    /// Whether or not normal legacy lists can be parsed.
    /// </summary>
    LegacyList = 8 | Legacy,

    /// <summary>
    /// Whether or not single modern lists can be parsed.
    /// </summary>
    ModernSingle = 16 | Modern,

    /// <summary>
    /// Whether or not normal modern lists can be parsed.
    /// </summary>
    ModernList = 32 | Modern
}