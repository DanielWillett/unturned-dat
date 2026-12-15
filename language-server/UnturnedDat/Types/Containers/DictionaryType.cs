using System;
using System.Collections.Generic;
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
        IContextualTypeParser<EquatableArray<DictionaryPair<TValueType>>>,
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

    public bool TryReadValueFromJson<TDataRefReadContext>(
        in JsonElement json,
        out Optional<EquatableArray<DictionaryPair<TValueType>>> value,
        IType<EquatableArray<DictionaryPair<TValueType>>> valueType,
        ref TDataRefReadContext dataRefContext
    ) where TDataRefReadContext : IDataRefReadContext?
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
                        || !_valueType.Parser.TryReadValueFromJson(in valueElement, out o, _valueType, ref dataRefContext)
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
                    if (!_valueType.Parser.TryReadValueFromJson(in v, out o, _valueType, ref dataRefContext)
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
        TryParseVisitor v = default;
        VisitContext(ref args, ref ctx, ref v);
        value = v.Value;
        return v.Result;
    }

    private struct TryParseVisitor : IContextualTypeParserVisitor<EquatableArray<DictionaryPair<TValueType>>>
    {
        public bool Result;
        public Optional<EquatableArray<DictionaryPair<TValueType>>> Value;

        public void Accept(
            ref TypeParserArgs<EquatableArray<DictionaryPair<TValueType>>> args,
            ref FileEvaluationContext ctx,
            ObjectStackContext? stackContext
        )
        {
            ObjectStackDictionaryContext<TKeyType, TValueType> context = (ObjectStackDictionaryContext<TKeyType, TValueType>)stackContext!;
            Result = context.TryParse(out DictionaryPair<TValueType>[]? array);
            context.ApplyEvaluationContextChanges(ref ctx, ref args);
            Value = array == null ? Optional<EquatableArray<DictionaryPair<TValueType>>>.Null : new EquatableArray<DictionaryPair<TValueType>>(array);
        }
    }

    /// <inheritdoc />
    public bool VisitContext<TVisitor>(
        ref TypeParserArgs<EquatableArray<DictionaryPair<TValueType>>> args,
        ref FileEvaluationContext ctx,
        ref TVisitor visitor
    ) where TVisitor : IContextualTypeParserVisitor<EquatableArray<DictionaryPair<TValueType>>>
#if NET9_0_OR_GREATER
        , allows ref struct
#endif
    {
        ObjectStackDictionaryContext<TKeyType, TValueType> context;

        switch (args.ValueNode)
        {
            default:
                if (args.MissingValueBehavior == TypeParserMissingValueBehavior.FallbackToDefaultValue)
                {
                    context = new ObjectStackDictionaryContext<TKeyType, TValueType>(
                        0, args.BaseKey ?? string.Empty, 1, this, ref args, ref ctx, ObjectStackDictionaryContext.DictionaryContextType.DefaultValue
                    );
                }
                else
                {
                    context = new ObjectStackDictionaryContext<TKeyType, TValueType>(
                        0, args.BaseKey ?? string.Empty, 0, this, ref args, ref ctx, ObjectStackDictionaryContext.DictionaryContextType.NoValueGiven
                    );
                }
                break;

            case IDictionarySourceNode:
                context = new ObjectStackDictionaryContext<TKeyType, TValueType>(
                    0, args.BaseKey ?? string.Empty, 0, this, ref args, ref ctx, ObjectStackDictionaryContext.DictionaryContextType.Dictionary
                );
                break;

            case IListSourceNode:
                context = new ObjectStackDictionaryContext<TKeyType, TValueType>(
                    0, args.BaseKey ?? string.Empty, 0, this, ref args, ref ctx, ObjectStackDictionaryContext.DictionaryContextType.UnexpectedListNode
                );
                break;

            case IValueSourceNode:
                context = new ObjectStackDictionaryContext<TKeyType, TValueType>(
                    0, args.BaseKey ?? string.Empty, 0, this, ref args, ref ctx, ObjectStackDictionaryContext.DictionaryContextType.UnexpectedValueNode
                );
                break;

        }

        DatObjectStack.Push(context);
        try
        {
            visitor.Accept(ref args, ref ctx, context);
        }
        finally
        {
            DatObjectStack.Pop();
        }
        return true;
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