using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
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
/// Factory class for the <see cref="DictionaryType{TKeyType,TValueType}"/> type.
/// </summary>
public sealed class DictionaryType : ITypeFactory
{
    public const string TypeId = "Dictionary";

    /// <summary>
    /// Factory used to create <see cref="DictionaryType{TKeyType,TValueType}"/> values from JSON.
    /// </summary>
    public static ITypeFactory Factory { get; } = new DictionaryType();

    private DictionaryType() { }
    static DictionaryType() { }

    /// <summary>
    /// Create a new dictionary type.
    /// </summary>
    /// <typeparam name="TValueType">The type of values to read from the dictionary.</typeparam>
    /// <param name="args">Parameters for how the list should be parsed.</param>
    /// <param name="valueType">The value type of the dictionary.</param>
    public static DictionaryType<string, TValueType> Create<TValueType>(
        in DictionaryTypeArgs<TValueType> args,
        IType<TValueType> valueType)
        where TValueType : IEquatable<TValueType>
    {
        return new DictionaryType<string, TValueType>(in args, StringType.Instance, valueType);
    }

    /// <summary>
    /// Create a new dictionary type.
    /// </summary>
    /// <typeparam name="TKeyType">The type of keys to read from the dictionary.</typeparam>
    /// <typeparam name="TValueType">The type of values to read from the dictionary.</typeparam>
    /// <param name="args">Parameters for how the list should be parsed.</param>
    /// <param name="keyType">The key type of the dictionary.</param>
    /// <param name="valueType">The value type of the dictionary.</param>
    public static DictionaryType<TKeyType, TValueType> Create<TKeyType, TValueType>(
        in DictionaryTypeArgs<TValueType> args,
        IType<TKeyType> keyType,
        IType<TValueType> valueType)
        where TKeyType : IEquatable<TKeyType>
        where TValueType : IEquatable<TValueType>
    {
        return new DictionaryType<TKeyType, TValueType>(in args, keyType, valueType);
    }

    IType ITypeFactory.CreateType(in JsonElement typeDefinition, string typeId, IDatSpecificationReadContext spec, DatProperty owner, string context)
    {
        ValueTypeVisitor v;
        v.Result = null;
        v.Spec = spec;
        v.Owner = owner;
        v.Context = context;
        v.Json = typeDefinition;
        if (typeDefinition.TryGetProperty("ValueType"u8, out JsonElement element) && element.ValueKind != JsonValueKind.Null)
        {
            IType elementType = spec.ReadType(in element, owner, context);
            elementType.Visit(ref v);
        }
        else
        {
            throw new JsonException(
                string.Format(
                    Resources.JsonException_RequiredTypePropertyMissing,
                    "ValueType",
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

    private struct ValueTypeVisitor : ITypeVisitor
    {
        public IType? Result;
        public JsonElement Json;
        public IDatSpecificationReadContext Spec;
        public DatProperty Owner;
        public string Context;

        public void Accept<TValueType>(IType<TValueType> type) where TValueType : IEquatable<TValueType>
        {
            KeyTypeVisitor<TValueType> v;
            v.Result = null;
            v.Spec = Spec;
            v.Owner = Owner;
            v.Context = Context;
            v.Json = Json;
            v.SubType = type;
            if (Json.TryGetProperty("KeyType"u8, out JsonElement element) && element.ValueKind != JsonValueKind.Null)
            {
                IType countType = Spec.ReadType(in element, Owner, Context);
                countType.Visit(ref v);
            }
            else
            {
                v.Accept(StringType.Instance);
            }

            Result = v.Result;
        }
    }
    private struct KeyTypeVisitor<TValueType> : ITypeVisitor where TValueType : IEquatable<TValueType>
    {
        public IType? Result;
        public JsonElement Json;
        public IDatSpecificationReadContext Spec;
        public DatProperty Owner;
        public IType<TValueType> SubType;
        public string Context;

        public void Accept<TKeyType>(IType<TKeyType> type) where TKeyType : IEquatable<TKeyType>
        {
            Optional<int> minValue = Optional<int>.Null, maxValue = Optional<int>.Null;
            if (Json.TryGetProperty("MinimumCount"u8, out JsonElement element) && element.ValueKind != JsonValueKind.Null)
            {
                TypeConverterParseArgs<int> parseArgs = new TypeConverterParseArgs<int>(Int32Type.Instance);
                if (!TypeConverters.Int32.TryReadJson(in element, out minValue, ref parseArgs))
                    throw new JsonException(string.Format(
                            Resources.JsonException_FailedToParseValue,
                            Int32Type.TypeId,
                            Context.Length != 0 ? $"{Owner.FullName}.{Context}.MinimumCount" : $"{Owner.FullName}.MinimumCount"
                        )
                    );
            }

            if (Json.TryGetProperty("MaximumCount"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                TypeConverterParseArgs<int> parseArgs = new TypeConverterParseArgs<int>(Int32Type.Instance);
                if (!TypeConverters.Int32.TryReadJson(in element, out minValue, ref parseArgs))
                    throw new JsonException(string.Format(
                            Resources.JsonException_FailedToParseValue,
                            Int32Type.TypeId,
                            Context.Length != 0 ? $"{Owner.FullName}.{Context}.MaximumCount" : $"{Owner.FullName}.MaximumCount"
                        )
                    );
            }

            IValue<TValueType>? defaultValue = null;
            if (Json.TryGetProperty("DefaultValue"u8, out element))
            {
                DictionaryDataRefContext<TKeyType> c = default;
                c.KeyType = type;

                defaultValue = Spec.ReadValue(in element, SubType, Owner, ref c, Context.Length == 0 ? "DefaultValue" : $"{Context}.DefaultValue");
            }

            bool requireKeyType = Json.TryGetProperty("RequireKeyType"u8, out element)
                               && element.ValueKind != JsonValueKind.Null
                               && element.GetBoolean();

            Result = new DictionaryType<TKeyType, TValueType>(new DictionaryTypeArgs<TValueType>
            {
                MinimumCount = minValue.AsNullable(),
                MaximumCount = maxValue.AsNullable(),
                DefaultValue = defaultValue,
                RequireKeyType = requireKeyType
            }, type, SubType);
        }
    }
    private struct DictionaryDataRefContext<TKeyType> : IDataRefReadContext, ITypeVisitor
        where TKeyType: IEquatable<TKeyType>
    {
        public IDataRefTarget? Target;
        public IType<TKeyType> KeyType;
        public bool IsIndex;

        public bool TryReadTarget(ReadOnlySpan<char> root, IType? type, DatProperty owner, [NotNullWhen(true)] out IDataRefTarget? target)
        {
            ReadOnlySpan<char> index = "Index", key = "Key";
            if (root.Equals(index, StringComparison.OrdinalIgnoreCase))
            {
                IsIndex = true;
                type?.Visit(ref this);
                if (Target != null)
                {
                    target = Target;
                    return true;
                }

                target = new IndexDataRef<int>(Int32Type.Instance);
                return true;
            }
            
            if (root.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                IsIndex = false;
                type?.Visit(ref this);
                if (Target != null)
                {
                    target = Target;
                    return true;
                }

                target = new KeyDataRef<TKeyType>(KeyType);
                return true;
            }
            
            target = null;
            return false;
        }

        public void Accept<TValue>(IType<TValue> type) where TValue : IEquatable<TValue>
        {
            if (IsIndex)
            {
                Target = new IndexDataRef<TValue>(type);
            }
            else
            {
                Target = new KeyDataRef<TValue>(type);
            }
        }
    }
}

/// <summary>
/// A container type which allows an arbitrary modern dictionary of keys to <see cref="TValueType"/> values.
/// <para>
/// Supports the following properties:
/// <list type="bullet">
///     <item><c><see cref="IType{TValue}"/> ElementType</c> - The type of values in the dictionary - required.</item>
///     <item><c><see cref="IType{TValue}"/> KeyType</c> - Type used to parse keys. Defaults to <see cref="StringType"/>.</item>
///     <item><c><see cref="int"/> MinimumCount</c> - Minimum number of keys (inclusive).</item>
///     <item><c><see cref="int"/> MaximumCount</c> - Maximum number of keys (inclusive).</item>
///     <item><c><see cref="IValue{TValue}"/> DefaultValue</c> - Default value for a key with no value.</item>
///     <item><c><see cref="bool"/> RequireKeyType</c> - Whether or not it's an error to have a key that isn't a valid value of <c>KeyType</c>. Defaults to <see langword="false"/>.</item>
/// </list>
/// </para>
/// </summary>
/// <remarks>Use the factory methods in <see cref="DictionaryType"/> to create a list type.</remarks>
/// <typeparam name="TKeyType">The type of value to read from the keys of the dictionary. Defaults to <see cref="string"/>.</typeparam>
/// <typeparam name="TValueType">The type of value to read from the values of the dictionary.</typeparam>
public class DictionaryType<TKeyType, TValueType>
    : BaseType<EquatableArray<DictionaryPair<TValueType>>, DictionaryType<TKeyType, TValueType>>,
        ISemanticTypeParser<EquatableArray<DictionaryPair<TValueType>>>,
        IReferencingType,
        IDictionaryType,
        IAutoCompleteProviderType,
        IDictionaryAutoCompleteProvider
    where TKeyType : IEquatable<TKeyType>
    where TValueType : IEquatable<TValueType>
{
    internal readonly DictionaryTypeArgs<TValueType> Options;
    private readonly IType<TKeyType> _keyType;
    private readonly IType<TValueType> _valueType;
    internal readonly int? MinimumCount;
    internal readonly int? MaximumCount;

    public override string Id => DictionaryType.TypeId;

    public override string DisplayName { get; }

    public override ITypeParser<EquatableArray<DictionaryPair<TValueType>>> Parser => this;

    public override PropertySearchTrimmingBehavior TrimmingBehavior => (PropertySearchTrimmingBehavior)Math.Max((int)_keyType.TrimmingBehavior, (int)_valueType.TrimmingBehavior);

    IType IDictionaryType.KeyType => _keyType;
    IType IDictionaryType.ValueType => _valueType;

    /// <summary>
    /// The type of value used for the key-value-pair keys. Usually just <see cref="StringType"/>.
    /// </summary>
    public IType<TKeyType> KeyType => _keyType;

    /// <summary>
    /// The type of value used for the key-value-pair values.
    /// </summary>
    public IType<TValueType> ValueType => _valueType;

    /// <inheritdoc />
    public OneOrMore<IType> ReferencedTypes
    {
        get
        {
            if (field.IsNull)
            {
                field = new OneOrMore<IType>([ _keyType, _valueType ]);
            }

            return field;
        }
    }

    /// <summary>
    /// Use the factory methods in <see cref="DictionaryType"/> to create a list type.
    /// </summary>
    internal DictionaryType(in DictionaryTypeArgs<TValueType> args, IType<TKeyType> keyType, IType<TValueType> valueType)
    {
        Options = args;
        _valueType = valueType;
        _keyType = keyType;
        DisplayName = _keyType.Equals(StringType.Instance)
                          ? string.Format(Resources.Type_Name_Dictionary_Generic_String, valueType.DisplayName)
                          : string.Format(Resources.Type_Name_Dictionary_Generic, keyType.DisplayName, valueType.DisplayName);

        MinimumCount = args.MinimumCount;
        if (MinimumCount is <= 0)
            MinimumCount = null;

        MaximumCount = args.MaximumCount;
        if (MaximumCount is < 0)
            MaximumCount = null;
    }

    #region JSON

    public override void WriteToJson(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        writer.WriteStartObject();

        WriteTypeName(writer);
        writer.WritePropertyName("ElementType"u8);
        _valueType.WriteToJson(writer, options);

        if (MinimumCount is > 0)
            writer.WriteNumber("MinimumCount"u8, MinimumCount.Value);

        if (MaximumCount is > 0)
            writer.WriteNumber("MaximumCount"u8, MaximumCount.Value);

        if (Options.DefaultValue != null)
        {
            writer.WritePropertyName("DefaultValue"u8);
            Options.DefaultValue.WriteToJson(writer, options);
        }

        if (!_keyType.Equals(StringType.Instance))
        {
            writer.WritePropertyName("KeyType"u8);
            _keyType.WriteToJson(writer, options);
        }

        if (Options.RequireKeyType)
            writer.WriteBoolean("RequireKeyType"u8, true);
        
        writer.WriteEndObject();
    }

    public bool TryReadValueFromJson<TDataRefReadContext>(in JsonElement json,
        out Optional<EquatableArray<DictionaryPair<TValueType>>> value,
        IType<EquatableArray<DictionaryPair<TValueType>>> valueType,
        IDatSpecificationReadContext readContext,
        ref TDataRefReadContext dataRefContext) where TDataRefReadContext : IDataRefReadContext?
    {
        value = Optional<EquatableArray<DictionaryPair<TValueType>>>.Null;
        switch (json.ValueKind)
        {
            case JsonValueKind.Null:
                value = EquatableArray<DictionaryPair<TValueType>>.Empty;
                return true;

            case JsonValueKind.Array:
                Optional<TValueType> o;
                int len = json.GetArrayLength();
                DictionaryPair<TValueType>[] arr = new DictionaryPair<TValueType>[len];
                for (int i = 0; i < len; ++i)
                {
                    JsonElement element = json[i];
                    if (element.ValueKind != JsonValueKind.Object
                        || !element.TryGetProperty("Key"u8, out JsonElement keyElement)
                        || keyElement.ValueKind != JsonValueKind.String
                        || !element.TryGetProperty("Value"u8, out JsonElement valueElement)
                        || !_valueType.Parser.TryReadValueFromJson(in valueElement, out o, _valueType, readContext, ref dataRefContext)
                        || !o.TryGetValueOrNull(out TValueType? parsedValue))
                    {
                        return false;
                    }

                    arr[i] = new DictionaryPair<TValueType>(keyElement.GetString()!, parsedValue);
                }

                value = new EquatableArray<DictionaryPair<TValueType>>(arr);
                return true;

            case JsonValueKind.Object:
                JsonElement.ObjectEnumerator objectEnumerator = json.EnumerateObject();
                List<DictionaryPair<TValueType>> list = new List<DictionaryPair<TValueType>>();
                foreach (JsonProperty property in objectEnumerator)
                {
                    JsonElement v = property.Value;
                    if (!_valueType.Parser.TryReadValueFromJson(in v, out o, _valueType, readContext, ref dataRefContext)
                     || !o.TryGetValueOrNull(out TValueType? parsedValue))
                    {
                        return false;
                    }

                    list.Add(new DictionaryPair<TValueType>(property.Name, parsedValue));
                }

                value = new EquatableArray<DictionaryPair<TValueType>>(list);
                return true;

            default:
                return false;
        }
    }

    public void WriteValueToJson(Utf8JsonWriter writer, EquatableArray<DictionaryPair<TValueType>> value, IType<EquatableArray<DictionaryPair<TValueType>>> valueType, JsonSerializerOptions options)
    {
        if (value.Array == null || value.Array.Length == 0)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();

        foreach (DictionaryPair<TValueType> kvp in value.Array)
        {
            if (kvp.Key == null)
                continue;

            writer.WriteStartObject();

            writer.WriteString("Key"u8, kvp.Key);

            writer.WritePropertyName("Value"u8);
            TValueType? v = kvp.Value;
            if (v == null)
            {
                writer.WriteNullValue();
            }
            else
            {
                _valueType.Parser.WriteValueToJson(writer, v, _valueType, options);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    #endregion

    protected override bool Equals(DictionaryType<TKeyType, TValueType> other)
    {
        return _valueType.Equals(other._valueType) && _keyType.Equals(other._keyType) && Options.Equals(in other.Options);
    }

    public bool TryParse(
        ref TypeParserArgs<EquatableArray<DictionaryPair<TValueType>>> args,
        ref FileEvaluationContext ctx,
        out Optional<EquatableArray<DictionaryPair<TValueType>>> value)
    {
        ReadResult result = default;
        CreateModelOrGetValue(ref args, ref ctx, ref result);
        value = result.Value;
        return result.Success;
    }

    /// <inheritdoc />
    public FileModelValue TryParseSemantic(
        ref TypeParserArgs<EquatableArray<DictionaryPair<TValueType>>> args,
        ref FileEvaluationContext ctx,
        out Optional<EquatableArray<DictionaryPair<TValueType>>> value)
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
        public Optional<EquatableArray<DictionaryPair<TValueType>>> Value;
        public bool Success;
        public bool ReadModel;
    }
    private void GetFailedValue(ref TypeParserArgs<EquatableArray<DictionaryPair<TValueType>>> args, ref ReadResult result)
    {
        if (!result.ReadModel)
            return;

        result.Model = new FileModelNonSemanticValue
        {
            Type = this,
            IsIncluded = false,
            ValueNode = null,
            Location = SpecPropertyContext.Unspecified,
            Result = args.Result == TypeParserResult.Successful ? TypeParserResult.Failed : args.Result,
            Value = null
        };
    }

    private void CreateModelOrGetValue(ref TypeParserArgs<EquatableArray<DictionaryPair<TValueType>>> args, ref FileEvaluationContext ctx, ref ReadResult result)
    {
        switch (args.ValueNode)
        {
            default:
                if (args.MissingValueBehavior != TypeParserMissingValueBehavior.FallbackToDefaultValue)
                {
                    args.DiagnosticSink?.UNT2004_NoDictionary(ref args, args.ParentNode);
                    break;
                }

                if (!TypeParsers.TryApplyMissingValueBehaviorToNullValue(ref args, ref ctx, out Optional<EquatableArray<DictionaryPair<TValueType>>> value))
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
                        Location = SpecPropertyContext.Unspecified,
                        Result = args.Result,
                        ValueNode = null
                    };
                }
                return;

            case IDictionarySourceNode dictNode:
                ObjectStackDictionaryContext context = new ObjectStackDictionaryContext(
                    0, args.BaseKey ?? string.Empty, 0, this, ObjectStackDictionaryContext.DictionaryContextType.Dictionary
                );
                DatObjectStack.Push(context);
                try
                {
                    TryParseModernDictionary(context, ref args, ref ctx, ref result, dictNode);
                }
                finally
                {
                    DatObjectStack.Pop();
                }

                return;

            case IListSourceNode listNode:
                args.DiagnosticSink?.UNT2004_ListInsteadOfDictionary(ref args, listNode, this);
                break;

            case IValueSourceNode valueNode:
                args.DiagnosticSink?.UNT2004_ValueInsteadOfDictionary(ref args, valueNode, this);
                break;
        }

        args.Result = TypeParserResult.Failed;
    }

    private void TryParseModernDictionary(
        ObjectStackDictionaryContext context,
        ref TypeParserArgs<EquatableArray<DictionaryPair<TValueType>>> args,
        ref FileEvaluationContext ctx,
        ref ReadResult result,
        IDictionarySourceNode dictionaryNode)
    {
        ImmutableArray<ISourceNode> nodes = dictionaryNode.Children;
        int count = dictionaryNode.Count;
        CheckCount(ref args, count);
        if (count == 0)
        {
            result.Value = new Optional<EquatableArray<DictionaryPair<TValueType>>>(EquatableArray<DictionaryPair<TValueType>>.Empty);
            result.Success = true;
            args.Result = TypeParserResult.Successful;
            if (result.ReadModel)
            {
                result.Model = new FileModelDictionaryValue
                {
                    Context = PropertyResolutionContext.Modern,
                    Properties = ImmutableArray<FileModelProperty>.Empty,
                    Type = this,
                    Value = CreateValue(result.Value),
                    Result = TypeParserResult.Successful,
                    ValueNode = dictionaryNode,
                    IsIncluded = true,
                    Location = SpecPropertyContext.Unspecified
                };
            }

            return;
        }

        DictionaryPair<TValueType>[] outArray = new DictionaryPair<TValueType>[count];
        ImmutableArray<FileModelProperty>.Builder? properties = null;
        if (result.ReadModel)
        {
            properties = ImmutableArray.CreateBuilder<FileModelProperty>(count);
            properties.Count = count;
        }

        bool allPassed = true;
        bool disableErrorIfAllNotPassed = false;
        int index = 0;

        foreach (ISourceNode node in nodes)
        {
            if (node is not IPropertySourceNode property)
                continue;

            string key = property.Key;

            context.Index = index;
            context.Key = key;

            IAnyValueSourceNode? valueNode = property.Value;

            if (_keyType != null
                && Options.RequireKeyType
                && !TryParseKey(ref args, ref ctx, property))
            {
                allPassed = false;
                disableErrorIfAllNotPassed = true;
            }

            args.CreateSubTypeParserArgs(
                out TypeParserArgs<TValueType> parseArgs,
                valueNode,
                property,
                ValueType,
                LegacyExpansionFilter.Modern
            );

            DictionaryPair<TValueType> pair;
            TypeParserResult valueParseResult;
            bool needsDefaultValue = false;

            if (_valueType.Parser.TryParseSemanticOptional(ref parseArgs, ref ctx, out Optional<TValueType> parsedValue, result.ReadModel, out FileModelValue? modelValue))
            {
                if (parsedValue.TryGetValueOrNull(out TValueType? actualValue))
                {
                    pair = new DictionaryPair<TValueType>(key, actualValue);
                    valueParseResult = TypeParserResult.Successful;
                }
                else
                {
                    needsDefaultValue = true;
                    pair = default;
                    valueParseResult = TypeParserResult.Failed;
                }
            }
            else
            {
                needsDefaultValue = true;
                pair = default;
                valueParseResult = TypeParserResult.Failed;
            }

            if (needsDefaultValue)
            {
                TValueType? defaultValue;

                if (Options.DefaultValue != null && Options.DefaultValue.TryEvaluateValue(out Optional<TValueType> gottenValue, ref ctx) && gottenValue.HasValue)
                {
                    defaultValue = gottenValue.Value;
                    valueParseResult = TypeParserResult.UsedDefaultValue;
                }
                else
                {
                    allPassed = false;
                    defaultValue = default;
                    if (Options.DefaultValue == null)
                        valueParseResult = TypeParserResult.UsedDefaultValueNoneAvailable;
                }

                pair = new DictionaryPair<TValueType>(key, defaultValue);
            }

            if (result.ReadModel)
            {
                if (valueParseResult != TypeParserResult.Failed)
                    modelValue!.Result = valueParseResult;
                
                properties![index] = new FileModelProperty
                {
                    Value = modelValue!,
                    Position = ctx.RootPosition,
                    PrimaryPropertyNode = new PropertyNodeSpan(property),
                    PropertyNodes = OneOrMore<PropertyNodeSpan>.Null,
                    IsIncluded = true,
                    Property = null
                };
            }

            outArray[index] = pair;
            ++index;
        }

        if (!allPassed && disableErrorIfAllNotPassed)
        {
            args.ShouldIgnoreFailureDiagnostic = true;
        }

        context.Key = string.Empty;
        context.Index = -1;

        result.Success = allPassed;
        result.Value = new Optional<EquatableArray<DictionaryPair<TValueType>>>(new EquatableArray<DictionaryPair<TValueType>>(outArray));
        if (allPassed)
            args.Result = TypeParserResult.Successful;

        if (!result.ReadModel)
            return;

        result.Model = new FileModelDictionaryValue
        {
            Properties = properties!.MoveToImmutable(),
            Context = PropertyResolutionContext.Modern,
            Type = this,
            Value = CreateValue(result.Value),
            ValueNode = dictionaryNode,
            Result = args.Result,
            IsIncluded = true,
            Location = SpecPropertyContext.Unspecified
        };
    }

    private bool TryParseKey(
        ref TypeParserArgs<EquatableArray<DictionaryPair<TValueType>>> args,
        ref FileEvaluationContext ctx,
        IPropertySourceNode property)
    {
        // Optional<TKeyType> parsedKey;

        string key = property.Key;
        if (_keyType == null || _keyType.Equals(StringType.Instance))
        {
            // parsedKey = Unsafe.As<string, TKeyType>(ref key);
            return true;
        }

        ITypeParser<TKeyType> parser = _keyType.Parser;
        if (parser is TypeConverterParser<TKeyType> { CanUseTypeConverterDirectly: true } typeConverterParser)
        {
            ITypeConverter<TKeyType> converter = typeConverterParser.TypeConverter;
            args.CreateTypeConverterParseArgs(out TypeConverterParseArgs<TKeyType> parseArgs, _keyType);

            parseArgs.ValueRange = property.Range;
            parseArgs.TextAsString = key;

            if (converter.TryParse(key, ref parseArgs, out _ /* TKeyType? keyValue */))
            {
                // parsedKey = keyValue;
                return true;
            }

            parseArgs.DiagnosticSink?.UNT2004_Generic(ref parseArgs, key, _keyType);
        }
        else
        {
            AnySourceNodeProperties props = default;
            props.Range = property.Range;
            props.Index = property.Index;
            props.ChildIndex = property.ChildIndex;
            props.Depth = property.Depth;
            props.FirstCharacterIndex = property.FirstCharacterIndex;
            props.LastCharacterIndex = property.LastCharacterIndex;
            ValueNode fakeNode = ValueNode.Create(key, property.KeyIsQuoted, Comment.None, in props);

            args.CreateSubTypeParserArgs(out TypeParserArgs<TKeyType> parseArgs, fakeNode, args.ParentNode, _keyType, LegacyExpansionFilter.Modern);

            if (parser.TryParse(ref parseArgs, ref ctx, out _/* parsedKey */))
            {
                return true;
            }
        }

        // parsedKey = Optional<TKeyType>.Null;
        return false;
    }

    private void CheckCount(ref TypeParserArgs<EquatableArray<DictionaryPair<TValueType>>> args, int ct)
    {
        if (ct < MinimumCount)
        {
            args.DiagnosticSink?.UNT1024_Less(ref args, args.ParentNode, MinimumCount.Value);
        }

        if (ct > MaximumCount)
        {
            args.DiagnosticSink?.UNT1024_More(ref args, args.ParentNode, MaximumCount.Value);
        }
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(762457717, _valueType, _keyType, Options);
    }

    public void GetDictionaryKeyAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        IDictionarySourceNode dictionaryNode,
        IPropertySourceNode? existingPropertyNode,
        int insertIndex, in AutoCompleteContext keyContext)
    {
        if (_keyType is not IAutoCompleteProviderType { AutoCompleteProvider: IValueAutoCompleteProvider provider })
        {
            return;
        }

        provider.GetValueAutoCompleteCandidates(ref ctx, results, alreadyTypedPortion, existingPropertyNode, dictionaryNode, insertIndex, in keyContext);
    }

    /// <inheritdoc />
    public void GetDictionaryValueAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        IPropertySourceNode propertyNode,
        in AutoCompleteContext keyContext)
    {
        if (_valueType is not IAutoCompleteProviderType { AutoCompleteProvider: IValueAutoCompleteProvider provider })
        {
            return;
        }

        provider.GetValueAutoCompleteCandidates(ref ctx, results, alreadyTypedPortion, propertyNode.Value, propertyNode, 0, in keyContext);
    }

    IAutoCompleteProvider? IAutoCompleteProviderType.AutoCompleteProvider
        => _keyType is IAutoCompleteProviderType { AutoCompleteProvider: IValueAutoCompleteProvider }
           || _valueType is IAutoCompleteProviderType { AutoCompleteProvider: IValueAutoCompleteProvider } ? this : null;
}

/// <summary>
/// Parameters for <see cref="DictionaryType{TKeyType,TValueType}"/> types.
/// </summary>
/// <typeparam name="TValueType">The type of values to read from the elements of the list.</typeparam>
public readonly struct DictionaryTypeArgs<TValueType>
    where TValueType : IEquatable<TValueType>
{
    /// <summary>
    /// Minimum number of elements in the list (inclusive).
    /// </summary>
    public int? MinimumCount { get; init; }

    /// <summary>
    /// Maximum number of elements in the list (inclusive).
    /// </summary>
    public int? MaximumCount { get; init; }

    /// <summary>
    /// The default value for keys with missing values.
    /// </summary>
    /// <remarks>Values can use the '#Key' data-ref to refer to the key for the value being filled in for, or the '#Index' data-ref to refer to the index of the key/value pair being filled in for.</remarks>
    public IValue<TValueType>? DefaultValue { get; init; }

    /// <summary>
    /// Whether or not it's an error to have a key that isn't part of the key type.
    /// </summary>
    public bool RequireKeyType { get; init; }

    public bool Equals(in DictionaryTypeArgs<TValueType> other)
    {
        return MinimumCount.Equals(other.MinimumCount)
               && MaximumCount.Equals(other.MaximumCount)
               && RequireKeyType == other.RequireKeyType
               && (DefaultValue?.Equals(other.DefaultValue) ?? other.DefaultValue == null);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(MinimumCount, MaximumCount, RequireKeyType, DefaultValue);
    }
}