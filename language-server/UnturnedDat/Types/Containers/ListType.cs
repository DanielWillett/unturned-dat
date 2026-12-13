using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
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
        ITypeParser<EquatableArray<TElementType>>,
        IReferencingType,
        IListType,
        IAutoCompleteProviderType,
        IListValueAutoCompleteProvider
    where TElementType : IEquatable<TElementType>
    where TCountType : IEquatable<TCountType>
{
    private readonly ListTypeArgs<TCountType, TElementType> _args;
    private readonly IType<TElementType> _subType;
    private readonly ITypeConverter<TCountType>? _countConverter;
    private readonly IType<TCountType>? _countType;
    private readonly int? _minCount;
    private readonly int? _maxCount;
    private readonly int? _legacyMinCount;

    IType IListType.ElementType => _subType;

    public override string Id => ListType.TypeId;

    public override string DisplayName { get; }

    public override ITypeParser<EquatableArray<TElementType>> Parser => this;
    public override PropertySearchTrimmingBehavior TrimmingBehavior
    {
        get
        {
            PropertySearchTrimmingBehavior behavior;
            if ((_args.Mode & ListMode.Legacy) != 0)
            {
                if (_args.ElementContext != SpecPropertyContext.Unspecified)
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
        _args = args;
        _subType = subType;
        DisplayName = string.Format(Resources.Type_Name_List_Generic, subType.DisplayName);

        ITypeConverter<TCountType> countConverter = TypeConverters.Get<TCountType>();
        if ((args.Mode & ListMode.Legacy) != 0)
        {
            _countType = CommonTypes.GetIntegerType<TCountType>();
            _countConverter = countConverter;
        }

        countConverter.TryConvertTo(_args.MinimumCount, out Optional<int> newMinCount);
        countConverter.TryConvertTo(_args.MaximumCount, out Optional<int> newMaxCount);
        countConverter.TryConvertTo(_args.LegacyMinimumCount, out Optional<int> legacyMinCount);
        _minCount = newMinCount.AsNullable();
        if (_minCount is <= 0)
            _minCount = null;

        _maxCount = newMaxCount.AsNullable();
        if (_maxCount is < 0)
            _maxCount = null;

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

        if (_minCount is > 0)
            writer.WriteNumber("MinimumCount"u8, _minCount.Value);

        if (_maxCount is > 0)
            writer.WriteNumber("MaximumCount"u8, _maxCount.Value);

        if (_args.Mode != ListMode.ModernList)
            writer.WriteString("Mode"u8, _args.Mode.ToString());

        if (_args.LegacySingularKey != null)
            writer.WriteString("LegacySingularKey"u8, _args.LegacySingularKey);

        if (_args.LegacySingleKey != null)
            writer.WriteString("LegacySingleKey"u8, _args.LegacySingleKey);

        if (_args.SkipUnderscoreInLegacyKey)
            writer.WriteBoolean("SkipUnderscoreInLegacyKey"u8, _args.SkipUnderscoreInLegacyKey);

        if (_args.LegacyDefaultElementTypeValue != null)
        {
            writer.WritePropertyName("LegacyDefaultElementTypeValue"u8);
            _args.LegacyDefaultElementTypeValue.WriteToJson(writer, options);
        }

        if (_args.LegacyIncludedDefaultElementTypeValue != null)
        {
            writer.WritePropertyName("LegacyIncludedDefaultElementTypeValue"u8);
            _args.LegacyIncludedDefaultElementTypeValue.WriteToJson(writer, options);
        }

        if (_args.RequireUniqueValues)
            writer.WriteBoolean("RequireUniqueValues"u8, true);

        if (_args.ElementContext != SpecPropertyContext.Unspecified)
            writer.WriteString("ElementContext"u8, _args.ElementContext.ToString());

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
        return _subType.Equals(other._subType) && _args.Equals(in other._args);
    }

    private void CheckCount(ref int ct, ref TypeParserArgs<EquatableArray<TElementType>> args)
    {
        if (ct < _minCount)
        {
            args.DiagnosticSink?.UNT1024_Less(ref args, args.ParentNode, _minCount.Value);
        }

        if (ct > _maxCount)
        {
            args.DiagnosticSink?.UNT1024_More(ref args, args.ParentNode, _maxCount.Value);
            ct = _maxCount.Value;
        }
    }

    public bool TryParse(ref TypeParserArgs<EquatableArray<TElementType>> args, ref FileEvaluationContext ctx, out Optional<EquatableArray<TElementType>> value)
    {
        value = Optional<EquatableArray<TElementType>>.Null;
        bool legacy = (_args.Mode & ListMode.Legacy) != 0 && args.KeyFilter != LegacyExpansionFilter.Modern;
        bool modern = (_args.Mode & ListMode.Modern) != 0 && args.KeyFilter != LegacyExpansionFilter.Legacy;
        if (!modern && !legacy) modern = true;

        TElementType?[] array;

        if (legacy && (_args.Mode & ListMode.LegacySingle) == ListMode.LegacySingle)
        {
            string? singlePropertyName = _args.LegacySingleKey;
            
            if (string.IsNullOrEmpty(singlePropertyName))
                singlePropertyName = _args.LegacySingularKey;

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

            ObjectStackListContext context = new ObjectStackListContext(PropertyResolutionContext.Legacy, 0, 1, isSingle: true);
            DatObjectStack.Push(context);
            try
            {
                if (args.ParentNode is IPropertySourceNode { Parent: IDictionarySourceNode dictionary }
                    && dictionary.TryGetProperty(singlePropertyName, out IPropertySourceNode? singularProperty))
                {
                    args.ReferencedPropertySink?.AcceptReferencedProperty(singularProperty);

                    args.CreateSubTypeParserArgs(out TypeParserArgs<TElementType> parseArgs, singularProperty.Value, args.ParentNode, _subType, LegacyExpansionFilter.Modern);

                    if (!_subType.Parser.TryParse(ref parseArgs, ref ctx, out Optional<TElementType> element))
                    {
                        if (!parseArgs.ShouldIgnoreFailureDiagnostic)
                            args.DiagnosticSink?.UNT2004_Generic(ref args, singularProperty.Value == null ? "-" : singularProperty.Value.ToString()!, _subType);
                    }
                    else if (!element.HasValue)
                    {
                        // value = null;
                        args.Result = TypeParserResult.Successful;
                        return true;
                    }
                    else
                    {
                        array = new TElementType[1];
                        array[0] = element.Value;
                        value = new EquatableArray<TElementType>(array!);
                        args.Result = TypeParserResult.Successful;
                        return true;
                    }
                }
            }
            finally
            {
                DatObjectStack.Pop();
            }
        }

        bool allFailed = true;
        switch (args.ValueNode)
        {
            // null (no value)
            default:

                // count isn't present but count defaults to a value > 0 so the elements don't require a count
                if (legacy && (_args.Mode & ListMode.LegacyList) != 0 && _legacyMinCount.HasValue)
                {
                    int count = _legacyMinCount.Value;

                    IDictionarySourceNode? defaultDictionary = args.ParentNode as IDictionarySourceNode ?? (args.ParentNode as IPropertySourceNode)?.Parent as IDictionarySourceNode;
                    return TryReadLegacyList(count, ref args, ref ctx, out value, null, defaultDictionary);
                }

                if (args.MissingValueBehavior != TypeParserMissingValueBehavior.FallbackToDefaultValue)
                {
                    if (!modern)
                        args.DiagnosticSink?.UNT2004_NoValue(ref args, args.ParentNode);
                    else
                        args.DiagnosticSink?.UNT2004_NoList(ref args, args.ParentNode);
                    break;
                }

                return TypeParsers.TryApplyMissingValueBehaviorToNullValue(ref args, ref ctx, out value);

            // wrong type of value
            case IDictionarySourceNode dictionaryNode:
                if (!modern)
                    args.DiagnosticSink?.UNT2004_DictionaryInsteadOfValue(ref args, dictionaryNode, this);
                else
                    args.DiagnosticSink?.UNT2004_DictionaryInsteadOfList(ref args, dictionaryNode, this);

                break;

            case IListSourceNode listNode:
                if ((_args.Mode & ListMode.ModernList) != ListMode.ModernList)
                {
                    args.DiagnosticSink?.UNT2004_ListInsteadOfValue(ref args, listNode, this);
                    break;
                }

                int ct = listNode.Count;
                CheckCount(ref ct, ref args);
                if (ct == 0)
                {
                    value = EquatableArray<TElementType>.Empty;
                    args.Result = TypeParserResult.Successful;
                    return true;
                }

                array = new TElementType?[ct];
                int index = 0;
                ImmutableArray<ISourceNode> values = listNode.Children;
                ct = Math.Min(values.Length, ct);
                ObjectStackListContext context = new ObjectStackListContext(PropertyResolutionContext.Modern, -1, ct);
                DatObjectStack.Push(context);
                try
                {
                    for (int i = 0; i < ct; ++i)
                    {
                        context.Index = i;

                        ISourceNode node = values[i];
                        if (node is not IAnyValueSourceNode v)
                            continue;

                        args.CreateSubTypeParserArgs(out TypeParserArgs<TElementType> elementParseArgs, v, listNode, _subType, LegacyExpansionFilter.Modern);

                        if (!_subType.Parser.TryParse(ref elementParseArgs, ref ctx, out Optional<TElementType> elementType) || !elementType.HasValue)
                        {
                            if (!elementParseArgs.ShouldIgnoreFailureDiagnostic)
                            {
                                args.DiagnosticSink?.UNT2004_Generic(ref args, v.ToString()!, _subType);
                            }
                        }
                        else
                        {
                            array[index] = elementType.Value;
                            if (_args.RequireUniqueValues)
                            {
                                CheckUniqueValue(ref elementParseArgs, listNode, array, index);
                            }
                            ++index;
                            allFailed = false;
                        }
                    }
                }
                finally
                {
                    DatObjectStack.Pop();
                }

                value = new EquatableArray<TElementType>(array!, index);
                args.Result = allFailed ? TypeParserResult.Failed : TypeParserResult.Successful;
                return !allFailed;

            case IValueSourceNode valueNode:
                bool couldBeModernSingle = modern && (_args.Mode & ListMode.ModernSingle) == ListMode.ModernSingle && args.KeyFilter != LegacyExpansionFilter.Either;
                bool couldBeLegacyCount = legacy && (_args.Mode & ListMode.LegacyList) == ListMode.LegacyList && args.KeyFilter != LegacyExpansionFilter.Modern;
                if (!couldBeLegacyCount && !couldBeModernSingle)
                {
                    args.DiagnosticSink?.UNT2004_ValueInsteadOfList(ref args, valueNode, this);
                    break;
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
                            return false;
                        }
                    }

                    if (success)
                    {
                        CheckCount(ref count, ref args);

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

                        return TryReadLegacyList(count, ref args, ref ctx, out value, valueNode, defaultDictionary);
                    }

                    if (!couldBeModernSingle && !parseArgs.ShouldIgnoreFailureDiagnostic)
                    {
                        args.DiagnosticSink?.UNT2004_Generic(ref args, valueNode.Value, _countType);
                    }
                }

                if (couldBeModernSingle)
                {
                    context = new ObjectStackListContext(PropertyResolutionContext.Modern, 0, 1, isSingle: true);
                    DatObjectStack.Push(context);
                    try
                    {
                        args.CreateSubTypeParserArgs(out TypeParserArgs<TElementType> parseArgs, args.ValueNode, args.ParentNode, _subType, LegacyExpansionFilter.Modern);

                        if (!_subType.Parser.TryParse(ref parseArgs, ref ctx, out Optional<TElementType> element))
                        {
                            if (!parseArgs.ShouldIgnoreFailureDiagnostic)
                                args.DiagnosticSink?.UNT2004_Generic(ref args, valueNode.Value, _subType);
                        }
                        else if (!element.HasValue)
                        {
                            // value = null;
                            args.Result = TypeParserResult.Successful;
                            return true;
                        }
                        else
                        {
                            array = new TElementType[1];
                            array[0] = element.Value;
                            value = new EquatableArray<TElementType>(array!);
                            args.Result = TypeParserResult.Successful;
                            return true;
                        }
                    }
                    finally
                    {
                        DatObjectStack.Pop();
                    }
                }

                break;
        }

        args.Result = TypeParserResult.Failed;
        return false;
    }

    private bool TryReadLegacyList(
        int count,
        ref TypeParserArgs<EquatableArray<TElementType>> args,
        ref FileEvaluationContext ctx,
        out Optional<EquatableArray<TElementType>> value,
        IValueSourceNode? valueNode,
        IDictionarySourceNode? defaultDictionary
    )
    {
        ObjectStackListContext context = new ObjectStackListContext(PropertyResolutionContext.Legacy, -1, count);
        DatObjectStack.Push(context);
        try
        {
            string? singularPropertyName = _args.LegacySingularKey;

            if (string.IsNullOrEmpty(singularPropertyName))
            {
                if (args.ParentNode is IPropertySourceNode property)
                {
                    singularPropertyName = property.Key;
                }
                else
                {
                    singularPropertyName = SourceNodeExtensions.CombineKeys(
                        args.BaseKey,
                        args.Property?.GetFirstKey(LegacyExpansionFilter.Legacy) ?? string.Empty
                    );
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
            }

            IDictionarySourceNode? dictionaryNode = _args.ElementContext switch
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

            if (dictionaryNode == null)
            {
                value = Optional<EquatableArray<TElementType>>.Null;
                args.DiagnosticSink?.UNT2004_MissingFile(ref args, (ISourceNode?)valueNode ?? args.ParentNode);
                args.Result = TypeParserResult.Failed;
                return false;
            }

            TElementType?[] array = new TElementType?[count];
            bool allFailed = true;
            for (int i = 0; i < count; ++i)
            {
                context.Index = i;
                string newKey = CreateLegacyKey(singularPropertyName, i);
                bool needsDefault = false, wasIncluded = false;

                if (!dictionaryNode.TryGetProperty(newKey, out IPropertySourceNode? property)
                    && _subType.TrimmingBehavior <= PropertySearchTrimmingBehavior.CreatesSiblingPropertiesInSameFile)
                {
                    if (!_args.LegacyNoWarnOnMissingElement)
                        args.DiagnosticSink?.UNT1007(ref args, (ISourceNode?)valueNode ?? args.ParentNode, newKey);
                    needsDefault = true;
                }
                else
                {
                    wasIncluded = true;
                    TypeParserArgs<TElementType> elementParseArgs;
                    if (property != null)
                    {
                        args.ReferencedPropertySink?.AcceptReferencedProperty(property);
                        args.CreateSubTypeParserArgs(out elementParseArgs, property.Value, property, _subType, LegacyExpansionFilter.Either);
                    }
                    else
                    {
                        args.CreateSubTypeParserArgs(out elementParseArgs, null, dictionaryNode, _subType, LegacyExpansionFilter.Legacy);
                        elementParseArgs.BaseKey = newKey;
                    }

                    if (!_subType.Parser.TryParse(ref elementParseArgs, ref ctx, out Optional<TElementType> elementType) || !elementType.HasValue)
                    {
                        if (!elementParseArgs.ShouldIgnoreFailureDiagnostic)
                        {
                            args.DiagnosticSink?.UNT2004_Generic(ref args, property?.Value == null ? "-" : property.Value.ToString()!, _subType);
                        }

                        needsDefault = true;
                    }
                    else
                    {
                        array[i] = elementType.Value;
                        if (_args.RequireUniqueValues)
                        {
                            CheckUniqueValue(ref elementParseArgs, (ISourceNode?)valueNode ?? args.ParentNode, array, i);
                        }
                        allFailed = false;
                    }
                }

                if (!needsDefault)
                    continue;

                IValue<TElementType>? defaultValue = wasIncluded
                    ? _args.LegacyIncludedDefaultElementTypeValue ?? _args.LegacyDefaultElementTypeValue
                    : _args.LegacyDefaultElementTypeValue;

                if (defaultValue == null)
                    continue;

                DefaultValueVisitor v;
                v.Array = array;
                v.Index = i;
                defaultValue.VisitValue(ref v, ref ctx);
            }

            value = new EquatableArray<TElementType>(array!);
            args.Result = allFailed ? TypeParserResult.Failed : TypeParserResult.Successful;
            return !allFailed;
        }
        finally
        {
            DatObjectStack.Pop();
        }
    }

    private static void CheckUniqueValue(ref TypeParserArgs<TElementType> args, ISourceNode node, TElementType?[] array, int index)
    {
        if (args.DiagnosticSink == null)
            return;

        TElementType? value = array[index];

        EqualityVisitor<TElementType> visitor = default;
        visitor.Value = value;
        visitor.IsNull = value == null;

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

            args.DiagnosticSink?.UNT1027(ref args, node, index, i);
            args.ShouldIgnoreFailureDiagnostic = false;
        }
    }

    private struct DefaultValueVisitor : IValueVisitor
    {
        public TElementType?[] Array;
        public int Index;

        public void Accept<TValue>(IType<TValue> type, Optional<TValue> value) where TValue : IEquatable<TValue>
        {
            if (!value.HasValue)
                return;

            if (typeof(TValue) == typeof(TElementType))
            {
                Array[Index] = Unsafe.As<TValue, TElementType>(ref Unsafe.AsRef(in value.Value));
                return;
            }

            ConvertVisitor<TElementType> converter;
            converter.IsNull = false;
            converter.WasSuccessful = false;
            converter.Result = default;
            converter.Accept(value.Value);

            if (!converter.WasSuccessful)
                return;

            Array[Index] = converter.Result;
        }
    }

    private string CreateLegacyKey(string baseKey, int i)
    {
        if (string.IsNullOrEmpty(baseKey))
        {
            return i.ToString(CultureInfo.InvariantCulture);
        }
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
        int l = baseKey.Length + StringHelper.CountDigits(i);
        CreateLegacyKeyState state;
        state.BaseKey = baseKey;
        state.Index = i;
        if (_args.SkipUnderscoreInLegacyKey || (baseKey.Length > 0 && baseKey[^1] == '_'))
        {
            return string.Create(l, state, static (span, state) =>
            {
                state.BaseKey.AsSpan().CopyTo(span);
                state.Index.TryFormat(span.Slice(state.BaseKey.Length), out _, provider: CultureInfo.InvariantCulture);
            });
        }

        ++l;
        return string.Create(l, state, static (span, state) =>
        {
            state.BaseKey.AsSpan().CopyTo(span);
            span[state.BaseKey.Length] = '_';
            state.Index.TryFormat(span.Slice(state.BaseKey.Length + 1), out _, provider: CultureInfo.InvariantCulture);
        });
#else
        if (_args.SkipUnderscoreInLegacyKey)
        {
            return baseKey + i.ToString(CultureInfo.InvariantCulture);
        }

        return SourceNodeExtensions.CombineKeys(baseKey, i.ToString(CultureInfo.InvariantCulture));
#endif
    }

#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
    private struct CreateLegacyKeyState
    {
        public string BaseKey;
        public int Index;
    }
#endif

    public override int GetHashCode()
    {
        return HashCode.Combine(1745437037, _subType, _args);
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

        if (!_args.RequireUniqueValues)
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