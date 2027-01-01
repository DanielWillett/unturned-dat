using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project.Semantics;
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

                elementContext = elementContext switch
                {
                    SpecPropertyContext.CrossReferenceLocalization => SpecPropertyContext.Localization,
                    SpecPropertyContext.CrossReferenceProperty => SpecPropertyContext.Property,
                    SpecPropertyContext.CrossReferenceUnspecified => SpecPropertyContext.Unspecified,
                    _ => elementContext
                };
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
        ISemanticTypeParser<EquatableArray<TElementType>>,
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

    public bool TryReadValueFromJson<TDataRefReadContext>(in JsonElement json,
        out Optional<EquatableArray<TElementType>> value,
        IType<EquatableArray<TElementType>> valueType,
        IDatSpecificationReadContext readContext,
        ref TDataRefReadContext dataRefContext) where TDataRefReadContext : IDataRefReadContext?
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
                    if (!_subType.Parser.TryReadValueFromJson(in element, out o, _subType, readContext, ref dataRefContext) || !o.HasValue)
                    {
                        return false;
                    }

                    arr[i] = o.Value;
                }

                value = new EquatableArray<TElementType>(arr);
                return true;

            default:
                if (!_subType.Parser.TryReadValueFromJson(in json, out o, _subType, readContext, ref dataRefContext) || !o.HasValue)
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
    
    public bool TryParse(
        ref TypeParserArgs<EquatableArray<TElementType>> args,
        ref FileEvaluationContext ctx,
        out Optional<EquatableArray<TElementType>> value)
    {
        ReadResult result = default;
        CreateModelOrGetValue(ref args, ref ctx, ref result);
        value = result.Value;
        return result.Success;
    }

    /// <inheritdoc />
    public FileModelValue TryParseSemantic(ref TypeParserArgs<EquatableArray<TElementType>> args, ref FileEvaluationContext ctx, out Optional<EquatableArray<TElementType>> value)
    {
        ReadResult result = default;
        result.ReadModel = true;
        CreateModelOrGetValue(ref args, ref ctx, ref result);
        if (result.Model == null)
            GetFailedValue(ref args, ref result);
        value = result.Value;
        return result.Model!;
    }

    internal struct ReadResult
    {
        public FileModelValue? Model;
        public Optional<EquatableArray<TElementType>> Value;
        public bool Success;
        public bool ReadModel;
    }

    private void GetFailedValue(ref TypeParserArgs<EquatableArray<TElementType>> args, ref ReadResult result)
    {
        if (!result.ReadModel)
            return;

        result.Model = new FileModelNonSemanticValue
        {
            Type = this,
            IsIncluded = false,
            ValueNode = null,
            Location = Options.ElementContext == SpecPropertyContext.Unspecified ? (args.Property?.Context ?? SpecPropertyContext.Unspecified) : Options.ElementContext,
            Result = args.Result == TypeParserResult.Successful ? TypeParserResult.Failed : args.Result,
            Value = null
        };
    }

    private void CreateModelOrGetValue(ref TypeParserArgs<EquatableArray<TElementType>> args, ref FileEvaluationContext ctx, ref ReadResult result)
    {
        bool legacy = (Options.Mode & ListMode.Legacy) != 0 && args.KeyFilter != LegacyExpansionFilter.Modern;
        bool modern = (Options.Mode & ListMode.Modern) != 0 && args.KeyFilter != LegacyExpansionFilter.Legacy;
        if (!modern && !legacy) modern = true;

        ObjectStackListContext context;

        if (legacy && (Options.Mode & ListMode.LegacySingle) == ListMode.LegacySingle)
        {
            context = new ObjectStackListContext(
                PropertyResolutionContext.Legacy, 0, 1, this, ObjectStackListContext.ListContextType.SingleValue
            );

            DatObjectStack.Push(context);
            try
            {
                if (TryParseLegacySingleValue(ref args, ref ctx, ref result))
                {
                    return;
                }
            }
            finally
            {
                DatObjectStack.Pop();
            }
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
                    TryReadLegacyList(count, ref args, ref ctx, ref result, defaultDictionary, args.ParentNode as IPropertySourceNode);
                    return;
                }

                if (args.MissingValueBehavior == TypeParserMissingValueBehavior.FallbackToDefaultValue)
                {
                    if (!TypeParsers.TryApplyMissingValueBehaviorToNullValue(ref args, ref ctx, out Optional<EquatableArray<TElementType>> value))
                    {
                        return;
                    }

                    result.Success = true;
                    result.Value = value;
                    if (result.ReadModel)
                    {
                        result.Model = new FileModelNonSemanticValue
                        {
                            Type = this,
                            Value = CreateValue(value),
                            IsIncluded = false,
                            Location = args.KeyFilter == LegacyExpansionFilter.Legacy ? Options.ElementContext : SpecPropertyContext.Unspecified,
                            Result = args.Result,
                            ValueNode = null
                        };
                    }

                    return;
                }

                if ((Options.Mode & ListMode.LegacyList) == ListMode.LegacyList)
                    args.DiagnosticSink?.UNT2004_NoValue(ref args, args.ParentNode);
                else
                    args.DiagnosticSink?.UNT2004_NoList(ref args, args.ParentNode);
                args.Result = TypeParserResult.Failed;
                return;

            case IDictionarySourceNode dictNode:
                if (modern && (Options.Mode & ListMode.ModernSingle) == ListMode.ModernSingle)
                {
                    context = new ObjectStackListContext(
                        PropertyResolutionContext.Modern, 0, 1, this, ObjectStackListContext.ListContextType.SingleValue
                    );

                    DatObjectStack.Push(context);
                    try
                    {
                        TryParseModernSingleValue(ref args, ref ctx, ref result);
                    }
                    finally
                    {
                        DatObjectStack.Pop();
                    }
                    return;
                }

                // wrong type of value
                if (!modern)
                    args.DiagnosticSink?.UNT2004_DictionaryInsteadOfValue(ref args, dictNode, this);
                else
                    args.DiagnosticSink?.UNT2004_DictionaryInsteadOfList(ref args, dictNode, this);
                args.Result = TypeParserResult.Failed;
                return;

            case IListSourceNode listNode:
                if (args.KeyFilter != LegacyExpansionFilter.Modern
                    && (Options.Mode & ListMode.LegacySingle) == ListMode.LegacySingle
                    && (Options.Mode & ListMode.Modern) == 0)
                {
                    if (TryParseLegacySingleValue(ref args, ref ctx, ref result))
                    {
                        return;
                    }
                }

                if ((Options.Mode & ListMode.ModernList) != ListMode.ModernList)
                {
                    // wrong type of value
                    args.DiagnosticSink?.UNT2004_ListInsteadOfValue(ref args, listNode, this);
                    args.Result = TypeParserResult.Failed;
                    return;
                }

                TryReadModernList(ref args, ref ctx, ref result, listNode);
                return;

            case IValueSourceNode valueNode:
                bool couldBeModernSingle = modern && (Options.Mode & ListMode.ModernSingle) == ListMode.ModernSingle && args.KeyFilter != LegacyExpansionFilter.Either;
                bool couldBeLegacyCount = legacy && (Options.Mode & ListMode.LegacyList) == ListMode.LegacyList && args.KeyFilter != LegacyExpansionFilter.Modern;
                if (!couldBeLegacyCount && !couldBeModernSingle)
                {
                    args.DiagnosticSink?.UNT2004_ValueInsteadOfList(ref args, valueNode, this);
                    args.Result = TypeParserResult.Failed;
                    return;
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
                            args.DiagnosticSink?.UNT1024_Less(ref args, args.ParentNode, 0);
                            args.Result = TypeParserResult.Failed;
                            return;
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

                        TryReadLegacyList(count, ref args, ref ctx, ref result, defaultDictionary, valueNode.Parent as IPropertySourceNode);
                        return;
                    }

                    if (!couldBeModernSingle)
                    {
                        if (!parseArgs.ShouldIgnoreFailureDiagnostic)
                        {
                            args.DiagnosticSink?.UNT2004_Generic(ref args, valueNode.Value, (IType?)_countType ?? Int32Type.Instance);
                        }
                        args.Result = TypeParserResult.Failed;
                        return;
                    }
                }

                if (couldBeModernSingle)
                {
                    context = new ObjectStackListContext(
                        PropertyResolutionContext.Modern, 0, 1, this, ObjectStackListContext.ListContextType.SingleValue
                    );

                    DatObjectStack.Push(context);
                    try
                    {
                        TryParseModernSingleValue(ref args, ref ctx, ref result);
                    }
                    finally
                    {
                        DatObjectStack.Pop();
                    }
                    return;
                }

                args.Result = TypeParserResult.Failed;
                return;
        }
    }

    private bool TryParseLegacySingleValue(
        ref TypeParserArgs<EquatableArray<TElementType>> args,
        ref FileEvaluationContext ctx,
        ref ReadResult result)
    {
        string? singlePropertyName = Options.LegacySingleKey;
        if (string.IsNullOrEmpty(singlePropertyName))
            singlePropertyName = Options.LegacySingularKey;

        if (string.IsNullOrEmpty(singlePropertyName))
        {
            if (args.ParentNode is IPropertySourceNode property)
            {
                singlePropertyName = property.Key;
            }
            else
            {
                singlePropertyName = args.Property?.Key ?? string.Empty;
            }

            // trim 's' from end by default
            if (singlePropertyName.Length > 1 && singlePropertyName[^1] is 's' or 'S')
            {
                singlePropertyName = singlePropertyName[..^1];
            }
        }

        singlePropertyName = SourceNodeExtensions.CombineKeys(args.BaseKey, singlePropertyName);

#pragma warning disable IDE0018 // inline out
        // ReSharper disable once TooWideLocalVariableScope
        FileEvaluationContext altContext;
#pragma warning restore IDE0018
        scoped ref FileEvaluationContext activeContext = ref ctx;

        IDictionarySourceNode? parentDictionary;

        if (Options.ElementContext != SpecPropertyContext.Unspecified && Options.ElementContext != ctx.PropertyContext)
        {
            if (ctx.CreateInNewContext(Options.ElementContext, out altContext))
            {
                activeContext = ref altContext;
                parentDictionary = activeContext.File;
            }
            else
            {
                args.Result = TypeParserResult.Failed;
                args.DiagnosticSink?.UNT1030_Property(ref args, (ISourceNode?)args.ValueNode ?? args.ParentNode);
                return true;
            }
        }
        else if (args.ParentNode is IPropertySourceNode { Parent: IDictionarySourceNode dictionary })
        {
            parentDictionary = dictionary;
        }
        else
        {
            parentDictionary = args.ParentNode as IDictionarySourceNode;
        }

        if (parentDictionary == null || !parentDictionary.TryGetProperty(singlePropertyName, out IPropertySourceNode? singularProperty))
        {
            return false;
        }

        if (singularProperty != args.ParentNode)
        {
            args.ReferencedPropertySink?.AcceptReferencedProperty(args.CreateSubKeySpan(singularProperty));
        }

        args.CreateSubTypeParserArgs(out TypeParserArgs<TElementType> parseArgs, singularProperty.Value, args.ParentNode, _subType, LegacyExpansionFilter.Modern);

        ObjectStackListContext context = new ObjectStackListContext(
            PropertyResolutionContext.Legacy, 0, 1, this, ObjectStackListContext.ListContextType.SingleValue
        );
        DatObjectStack.Push(context);
        try
        {
            if (_subType.Parser.TryParseSemanticOptional(ref parseArgs, ref activeContext, out Optional<TElementType> value, result.ReadModel, out FileModelValue? subTypeValue))
            {
                if (!value.HasValue)
                {
                    result.Value = Optional<EquatableArray<TElementType>>.Null;
                }
                else
                {
                    TElementType[] array = new TElementType[1];
                    array[0] = value.Value!;
                    result.Value = new Optional<EquatableArray<TElementType>>(new EquatableArray<TElementType>(array));
                }

                args.Result = TypeParserResult.Successful;
                result.Success = true;
                if (result.ReadModel)
                {
                    result.Model = new FileModelListValue
                    {
                        Context = PropertyResolutionContext.Legacy,
                        Elements = ImmutableArray.Create(
                            new FileModelListElement
                            {
                                Value = subTypeValue!,
                                Index = 0
                            }
                        ),
                        CountProperty = null,
                        Type = this,
                        Value = CreateValue(result.Value),
                        Result = TypeParserResult.Successful,
                        ValueNode = subTypeValue!.ValueNode,
                        IsIncluded = true,
                        IsSingleValue = true,
                        Location = activeContext.PropertyContext == ctx.PropertyContext ? SpecPropertyContext.Unspecified : activeContext.PropertyContext
                    };
                }
            }
            else
            {
                if (!parseArgs.ShouldIgnoreFailureDiagnostic)
                {
                    args.DiagnosticSink?.UNT2004_Generic(ref args, singularProperty.Value == null ? "-" : singularProperty.Value.ToString()!, _subType);
                }

                args.Result = TypeParserResult.Failed;
            }
        }
        finally
        {
            DatObjectStack.Pop();
        }

        return true;

    }

    private void TryParseModernSingleValue(
        ref TypeParserArgs<EquatableArray<TElementType>> args,
        ref FileEvaluationContext ctx,
        ref ReadResult result)
    {
        args.CreateSubTypeParserArgs(out TypeParserArgs<TElementType> parseArgs, args.ValueNode, args.ParentNode, _subType, LegacyExpansionFilter.Modern);

        // ElementContext doesn't apply to modern values

        if (_subType.Parser.TryParseSemanticOptional(ref parseArgs, ref ctx, out Optional<TElementType> value, result.ReadModel, out FileModelValue? subTypeValue))
        {
            if (!value.HasValue)
            {
                result.Value = Optional<EquatableArray<TElementType>>.Null;
            }
            else
            {
                TElementType[] array = new TElementType[1];
                array[0] = value.Value!;
                result.Value = new Optional<EquatableArray<TElementType>>(new EquatableArray<TElementType>(array));
            }

            args.Result = TypeParserResult.Successful;
            result.Success = true;
            if (result.ReadModel)
            {
                result.Model = new FileModelListValue
                {
                    Context = PropertyResolutionContext.Modern,
                    Elements = ImmutableArray.Create(
                        new FileModelListElement
                        {
                            Value = subTypeValue!,
                            Index = 0
                        }
                    ),
                    CountProperty = null,
                    Type = this,
                    Value = CreateValue(result.Value),
                    Result = TypeParserResult.Successful,
                    ValueNode = subTypeValue!.ValueNode,
                    IsIncluded = true,
                    IsSingleValue = true,
                    Location = SpecPropertyContext.Unspecified
                };
            }
        }
        else
        {
            if (!parseArgs.ShouldIgnoreFailureDiagnostic)
            {
                string valueStr = args.ValueNode switch
                {
                    IValueSourceNode v => v.Value,
                    not null => args.ValueNode.ToString()!,
                    _ => "null"
                };
                args.DiagnosticSink?.UNT2004_Generic(ref args, valueStr, _subType);
            }

            args.Result = TypeParserResult.Failed;
        }
    }

    private void CheckCount(ref int ct, ref TypeParserArgs<EquatableArray<TElementType>> args)
    {
        if (ct < MinimumCount)
        {
            args.DiagnosticSink?.UNT1024_Less(ref args, args.ParentNode, MinimumCount.Value);
        }

        if (ct > MaximumCount)
        {
            args.DiagnosticSink?.UNT1024_More(ref args, args.ParentNode, MaximumCount.Value);
            ct = MaximumCount.Value;
        }
    }

    private void TryReadModernList(
        ref TypeParserArgs<EquatableArray<TElementType>> args,
        ref FileEvaluationContext ctx,
        ref ReadResult result,
        IListSourceNode listNode
    )
    {
        int count = listNode.Count;
        ObjectStackListContext context = new ObjectStackListContext(
            PropertyResolutionContext.Modern, -1, count, this, ObjectStackListContext.ListContextType.List
        );

        DatObjectStack.Push(context);
        try
        {
            CheckCount(ref count, ref args);

            if (count == 0)
            {
                result.Value = new Optional<EquatableArray<TElementType>>(EquatableArray<TElementType>.Empty);
                args.Result = TypeParserResult.Successful;
                result.Success = true;
                if (result.ReadModel)
                {
                    result.Model = new FileModelListValue
                    {
                        Context = PropertyResolutionContext.Modern,
                        Elements = ImmutableArray<FileModelListElement>.Empty,
                        Type = this,
                        Value = CreateValue(result.Value),
                        Result = TypeParserResult.Successful,
                        IsIncluded = args.ValueNode is IValueSourceNode,
                        ValueNode = args.ValueNode,
                        Location = SpecPropertyContext.Unspecified
                    };
                }
                return;
            }

            TElementType[] array = new TElementType[count];
            ImmutableArray<FileModelListElement>.Builder? elements = null;
            if (result.ReadModel)
            {
                elements = ImmutableArray.CreateBuilder<FileModelListElement>(count);
                elements.Count = count;
            }

            int index = 0;

            bool allFailed = true;
            foreach (ISourceNode node in listNode.Children)
            {
                if (node is not IAnyValueSourceNode valueNode)
                    continue;

                context.Index = index;

                args.CreateSubTypeParserArgs(out TypeParserArgs<TElementType> elementParseArgs, valueNode, listNode, _subType, LegacyExpansionFilter.Modern);

                bool failed;
                if (_subType.Parser.TryParseSemanticOptional(ref elementParseArgs, ref ctx, out Optional<TElementType> elementType, result.ReadModel, out FileModelValue? modelValue))
                {
                    if (result.ReadModel)
                    {
                        elements![index] = new FileModelListElement
                        {
                            Value = modelValue!,
                            Index = index
                        };
                    }

                    failed = !elementType.HasValue && typeof(TElementType).IsValueType;
                    if (!failed)
                    {
                        array[index] = elementType.Value!;
                        if (Options.RequireUniqueValues)
                        {
                            CheckUniqueValue(ref args, valueNode, array, index);
                        }

                        allFailed = false;
                    }
                }
                else
                {
                    failed = true;
                }

                if (failed && !elementParseArgs.ShouldIgnoreFailureDiagnostic)
                {
                    elementParseArgs.DiagnosticSink?.UNT2004_Generic(ref elementParseArgs, valueNode.ToString()!, _subType);
                }

                ++index;
            }

            context.Index = -1;

            args.Result = allFailed ? TypeParserResult.Failed : TypeParserResult.Successful;
            result.Value = new Optional<EquatableArray<TElementType>>(new EquatableArray<TElementType>(array));
            result.Success = !allFailed;
            if (!result.ReadModel)
                return;

            result.Model = new FileModelListValue
            {
                Elements = elements!.MoveToImmutable(),
                Context = PropertyResolutionContext.Modern,
                Type = this,
                Value = CreateValue(result.Value),
                Result = args.Result,
                ValueNode = listNode,
                IsIncluded = true,
                Location = SpecPropertyContext.Unspecified
            };
        }
        finally
        {
            DatObjectStack.Pop();
        }
    }

    private void TryReadLegacyList(
        int count,
        ref TypeParserArgs<EquatableArray<TElementType>> args,
        ref FileEvaluationContext ctx,
        ref ReadResult result,
        IDictionarySourceNode? defaultDictionary,
        IPropertySourceNode? countProperty
    )
    {
        ObjectStackListContext context = new ObjectStackListContext(
            PropertyResolutionContext.Legacy, -1, count, this, ObjectStackListContext.ListContextType.List
        );
        DatObjectStack.Push(context);
        try
        {
            string singularPropertyName = GetLegacySingularPropertyName(ref args, out int propertySpanOffset);

            IDictionarySourceNode? dictionaryNode = GetLegacyRootDictionaryNode(ref args, ref ctx, defaultDictionary);

            if (dictionaryNode == null)
            {
                args.DiagnosticSink?.UNT2004_MissingFile(ref args, (ISourceNode?)args.ValueNode ?? args.ParentNode);
                args.Result = TypeParserResult.Failed;
                return;
            }

            CheckCount(ref count, ref args);

            if (count == 0)
            {
                result.Value = new Optional<EquatableArray<TElementType>>(EquatableArray<TElementType>.Empty);
                args.Result = TypeParserResult.Successful;
                result.Success = true;
                if (result.ReadModel)
                {
                    result.Model = new FileModelListValue
                    {
                        Context = PropertyResolutionContext.Legacy,
                        Elements = ImmutableArray<FileModelListElement>.Empty,
                        Type = this,
                        Value = CreateValue(result.Value),
                        Result = TypeParserResult.Successful,
                        IsIncluded = args.ValueNode is IValueSourceNode,
                        ValueNode = args.ValueNode,
                        Location = Options.ElementContext,
                        CountProperty = countProperty
                    };
                }
                return;
            }

            TElementType[] array = new TElementType[count];
            ImmutableArray<FileModelListElement>.Builder? elements = null;
            if (result.ReadModel)
            {
                elements = ImmutableArray.CreateBuilder<FileModelListElement>(count);
                elements.Count = count;
            }

            bool allFailed = true;

            for (int i = 0; i < count; ++i)
            {
                context.Index = i;
                if (ParseLegacyElement(
                        ref args, ref ctx, i, dictionaryNode, singularPropertyName, propertySpanOffset, elements, out Optional<TElementType> element, out IPropertySourceNode? node
                    ))
                {
                    allFailed = false;
                    if (Options.RequireUniqueValues)
                    {
                        CheckUniqueValue(ref args, node ?? args.ParentNode, array, i);
                    }

                    array[i] = element.Value!;
                }
                else
                {
                    array[i] = default!;
                }
            }

            context.Index = -1;

            if (!allFailed)
            {
                args.Result = TypeParserResult.Successful;
                result.Success = true;
            }

            result.Value = new Optional<EquatableArray<TElementType>>(new EquatableArray<TElementType>(array));

            if (!result.ReadModel)
                return;

            bool included = countProperty?.Value != null;
            if (!included)
            {
                for (int i = 0; i < elements!.Count; ++i)
                {
                    if (!elements[i].Value.IsIncluded)
                        continue;

                    included = true;
                    break;
                }
            }

            result.Model = new FileModelListValue
            {
                Elements = elements!.MoveToImmutable(),
                Type = this,
                CountProperty = countProperty,
                Context = PropertyResolutionContext.Legacy,
                Value = CreateValue(result.Value),
                IsIncluded = included,
                Result = args.Result,
                Location = Options.ElementContext,
                ValueNode = null
            };
        }
        finally
        {
            DatObjectStack.Pop();
        }
    }

    private bool ParseLegacyElement(
        ref TypeParserArgs<EquatableArray<TElementType>> args,
        ref FileEvaluationContext ctx,
        int index,
        IDictionarySourceNode dictionaryNode,
        string singularPropertyName,
        int propertySpanOffset,
        ImmutableArray<FileModelListElement>.Builder? elements,
        out Optional<TElementType> element,
        out IPropertySourceNode? node
    )
    {
        IValueSourceNode? valueNode = args.ValueNode as IValueSourceNode;

        string newKey = CreateLegacyKey(singularPropertyName, index, out _);
        bool needsDefault, wasIncluded = false;

        if (!dictionaryNode.TryGetProperty(newKey, out IPropertySourceNode? property)
            && _subType.TrimmingBehavior <= PropertySearchTrimmingBehavior.CreatesSiblingPropertiesInSameFile)
        {
            node = null;

            if (!Options.LegacyNoWarnOnMissingElement)
                args.DiagnosticSink?.UNT1007(ref args, (ISourceNode?)valueNode ?? args.ParentNode, newKey);

            needsDefault = true;
            element = Optional<TElementType>.Null;
        }
        else
        {
            node = property;

            wasIncluded = true;
            TypeParserArgs<TElementType> elementParseArgs;
            if (property != null)
            {
                args.ReferencedPropertySink?.AcceptReferencedProperty(new PropertyNodeSpan(property, propertySpanOffset));
                args.CreateSubTypeParserArgs(out elementParseArgs, property.Value, property, _subType, LegacyExpansionFilter.Either);
            }
            else
            {
                args.CreateSubTypeParserArgs(out elementParseArgs, null, dictionaryNode, _subType, LegacyExpansionFilter.Legacy);
                elementParseArgs.BaseKey = newKey;
            }

            // legacy list properties should be referenced
            elementParseArgs.ReferencedPropertySink =
                _subType.TrimmingBehavior > PropertySearchTrimmingBehavior.ExactPropertyOnly
                    ? args.ReferencedPropertySink.TakeOnlyPrefix(singularPropertyName.Length)
                    : args.ReferencedPropertySink;

            if (_subType.Parser.TryParseSemanticOptional(ref elementParseArgs, ref ctx, out element, elements != null, out FileModelValue? modelValue))
            {
                elements?[index] = new FileModelListElement
                {
                    Value = modelValue!,
                    Index = index
                };

                needsDefault = typeof(TElementType).IsValueType && !element.HasValue;
            }
            else
            {
                needsDefault = true;
            }

            if (needsDefault && !elementParseArgs.ShouldIgnoreFailureDiagnostic)
            {
                elementParseArgs.DiagnosticSink?.UNT2004_Generic(ref elementParseArgs, property?.Value == null ? "-" : property.Value.ToString()!, _subType);
            }
        }

        if (!needsDefault)
            return true;

        IValue<TElementType>? defaultValue = wasIncluded
            ? Options.LegacyIncludedDefaultElementTypeValue ?? Options.LegacyDefaultElementTypeValue
            : Options.LegacyDefaultElementTypeValue;

        element = Optional<TElementType>.Null;
        bool success = defaultValue == null || !defaultValue.TryEvaluateValue(out element, ref ctx);

        TypeParserResult r;
        if (success)
        {
            r = ReferenceEquals(defaultValue, Options.LegacyIncludedDefaultElementTypeValue) ? TypeParserResult.UsedIncludedDefaultValue : TypeParserResult.UsedDefaultValue;
        }
        else
        {
            r = defaultValue == null ? wasIncluded ? TypeParserResult.MissingIncludedDefaultValue : TypeParserResult.MissingDefaultValue : TypeParserResult.Failed;
        }

        elements?[index] = new FileModelListElement
        {
            Value = new FileModelNonSemanticValue
            {
                Type = _subType,
                Value = _subType.CreateValue(element),
                ValueNode = elements[index]?.Value.ValueNode,
                Result = r,
                IsIncluded = elements[index]?.Value.IsIncluded ?? false,
                Location = ctx.PropertyContext
            },
            Index = index
        };

        return success;
    }

    private IDictionarySourceNode? GetLegacyRootDictionaryNode(ref TypeParserArgs<EquatableArray<TElementType>> args, ref FileEvaluationContext ctx, IDictionarySourceNode? defaultDictionary)
    {
        return Options.ElementContext switch
        {
            SpecPropertyContext.Localization or SpecPropertyContext.CrossReferenceLocalization
                => args.ParentNode.File is IAssetSourceFile asset
                    ? asset.GetDefaultLocalizationFile(ctx.Services)
                    : defaultDictionary,

            SpecPropertyContext.Property or SpecPropertyContext.CrossReferenceProperty
                => args.ParentNode.File is ILocalizationSourceFile lcl
                    ? lcl.Asset
                    : defaultDictionary,

            _ => defaultDictionary
        };
    }

    private string GetLegacySingularPropertyName(ref TypeParserArgs<EquatableArray<TElementType>> args, out int propertySpanOffset)
    {
        string? singularPropertyName = Options.LegacySingularKey;

        if (string.IsNullOrEmpty(singularPropertyName))
        {
            if (args.Property == null && args.ParentNode is IPropertySourceNode property)
            {
                singularPropertyName = property.Key;
                propertySpanOffset = 0;
            }
            else
            {
                singularPropertyName = SourceNodeExtensions.CombineKeys(
                    args.BaseKey,
                    args.Property?.GetFirstKey(LegacyExpansionFilter.Legacy) ?? string.Empty
                );
                propertySpanOffset = args.GetBaseKeyOffset(singularPropertyName);
            }

            // trim 's' from end by default
            if (singularPropertyName.Length > 1 && singularPropertyName[^1] is 's' or 'S')
            {
                singularPropertyName = singularPropertyName[..^1];
            }
        }
        else
        {
            singularPropertyName = SourceNodeExtensions.CombineKeys(args.BaseKey, singularPropertyName);
            propertySpanOffset = args.GetBaseKeyOffset(singularPropertyName);
        }

        return singularPropertyName;
    }

    private string CreateLegacyKey(string baseKey, int i, out int extraCharsLength)
    {
        if (string.IsNullOrEmpty(baseKey))
        {
            string str = i.ToString(CultureInfo.InvariantCulture);
            extraCharsLength = str.Length;
            return str;
        }
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
        int digitCt = StringHelper.CountDigits(i);
        int l = baseKey.Length + digitCt;
        CreateLegacyKeyState state;
        state.BaseKey = baseKey;
        state.Index = i;
        if (Options.SkipUnderscoreInLegacyKey || (baseKey.Length > 0 && baseKey[^1] == '_'))
        {
            extraCharsLength = digitCt;
            return string.Create(l, state, static (span, state) =>
            {
                state.BaseKey.AsSpan().CopyTo(span);
                state.Index.TryFormat(span.Slice(state.BaseKey.Length), out _, provider: CultureInfo.InvariantCulture);
            });
        }

        ++l;
        extraCharsLength = digitCt + 1;
        return string.Create(l, state, static (span, state) =>
        {
            state.BaseKey.AsSpan().CopyTo(span);
            span[state.BaseKey.Length] = '_';
            state.Index.TryFormat(span.Slice(state.BaseKey.Length + 1), out _, provider: CultureInfo.InvariantCulture);
        });
#else
        string numStr = i.ToString(CultureInfo.InvariantCulture);
        if (Options.SkipUnderscoreInLegacyKey)
        {
            extraCharsLength = numStr.Length;
            return baseKey + numStr;
        }

        extraCharsLength = numStr.Length + 1;
        return SourceNodeExtensions.CombineKeys(baseKey, numStr);
#endif
    }

#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
    private struct CreateLegacyKeyState
    {
        public string BaseKey;
        public int Index;
    }
#endif

    private static void CheckUniqueValue(ref TypeParserArgs<EquatableArray<TElementType>> args, ISourceNode node, TElementType?[] array, int index)
    {
        if (args.DiagnosticSink == null)
            return;

        TElementType? value = array[index];

        EqualityVisitor<TElementType> visitor = default;
        visitor.Value = value;
        visitor.IsNull = value == null;

        bool oldShouldIgnoreArgs = args.ShouldIgnoreFailureDiagnostic;
        for (int i = 0; i < index; ++i)
        {
            TElementType? other = array[i];

            visitor.Accept(other);

            if (!visitor.Success)
                continue;

            visitor.Success = false;

            if (!visitor.IsEqual)
                continue;

            visitor.IsEqual = false;

            args.DiagnosticSink?.UNT1027(
                ref args,
                node,
                args.Property?.Key ?? args.BaseKey ?? (node as IPropertySourceNode)?.Key ?? args.ParentNode.ToString()!,
                index,
                i
            );
        }

        args.ShouldIgnoreFailureDiagnostic = oldShouldIgnoreArgs;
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