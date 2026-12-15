using System;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Values;

/// <summary>
/// Object stack type for <see cref="DictionaryType{TKeyType,TValueType}"/> values.
/// </summary>
public abstract class ObjectStackDictionaryContext : ObjectStackContext
{
    /// <summary>
    /// The index of the key being parsed.
    /// </summary>
    public int Index { get; internal set; }

    /// <summary>
    /// The total number of keys being parsed.
    /// </summary>
    public int Count { get; }

    /// <summary>
    /// The text in the current key being parsed.
    /// </summary>
    public string Key { get; internal set; }

    /// <summary>
    /// The type of result being represented by ths context.
    /// </summary>
    public DictionaryContextType DictionaryContext { get; }

    internal ObjectStackDictionaryContext(int index, string key, int count, DictionaryContextType contextType) : base(PropertyResolutionContext.Modern)
    {
        Index = index;
        Key = key;
        Count = count;
        DictionaryContext = contextType;
    }

    /// <summary>
    /// Defines the type of result represented by a dictionary context.
    /// </summary>
    public enum DictionaryContextType
    {
        /// <summary>
        /// The dictionary was given in the correct format.
        /// </summary>
        Dictionary,

        /// <summary>
        /// A dictionary was given a list node instead of a dictionary node.
        /// </summary>
        UnexpectedListNode,

        /// <summary>
        /// A dictionary was given a value node instead of a dictionary node.
        /// </summary>
        UnexpectedValueNode,

        /// <summary>
        /// Using the default value for an excluded dictionary.
        /// </summary>
        DefaultValue,

        /// <summary>
        /// There was no value given where a list or number was expected.
        /// </summary>
        NoValueGiven
    }

    /// <summary>
    /// Try to read the dictionary value from this context. Only runs once, where further invocations are cached.
    /// </summary>
    /// <typeparam name="TValueType">The value type of the dictionary.</typeparam>
    /// <param name="array">The parsed array key-value-pairs. Keep in mind <see langword="null"/> values are valid even when <see langword="true"/> is returned.</param>
    /// <returns>Whether or not the key-value-pairs could be parsed.</returns>
    public bool TryParse<TValueType>(out DictionaryPair<TValueType>[]? array)
        where TValueType : IEquatable<TValueType>
    {
        if (!TryParse(out Array? a))
        {
            array = null;
            return false;
        }

        DictionaryPair<TValueType>[]? arr = a as DictionaryPair<TValueType>[];
        if (a != null && arr == null)
        {
            array = null;
            return false;
        }

        array = arr;
        return true;
    }

    /// <inheritdoc cref="TryParse{TValueType}"/>
    public abstract bool TryParse(out Array? array);
}

public sealed class ObjectStackDictionaryContext<TKeyType, TValueType> : ObjectStackDictionaryContext
    where TKeyType : IEquatable<TKeyType>
    where TValueType : IEquatable<TValueType>
{
    private DictionaryPair<TValueType>[]? _value;
    private bool _hasValue;

    private TypeParserArgs<EquatableArray<DictionaryPair<TValueType>>> _parserArgs;
    private FileEvaluationContext _evalContext;

    /// <summary>
    /// The dictionary type being parsed.
    /// </summary>
    public DictionaryType<TKeyType, TValueType> Type { get; }

    internal ObjectStackDictionaryContext(
        int index,
        string key,
        int count,
        DictionaryType<TKeyType, TValueType> type,
        ref TypeParserArgs<EquatableArray<DictionaryPair<TValueType>>> args,
        ref FileEvaluationContext ctx,
        DictionaryContextType contextType
    ) : base(index, key, count, contextType)
    {
        Type = type;
        _parserArgs = args;
        _evalContext = ctx;
    }

    internal void ApplyEvaluationContextChanges(ref FileEvaluationContext ctx, ref TypeParserArgs<EquatableArray<DictionaryPair<TValueType>>> args)
    {
        ctx = _evalContext;
        args = _parserArgs;
    }

    /// <inheritdoc />
    public override bool TryParse(out Array? arrayBox)
    {
        if (_hasValue)
        {
            arrayBox = _value;
            return true;
        }

        DictionaryPair<TValueType>[]? array;

        switch (DictionaryContext)
        {
            case DictionaryContextType.Dictionary:
                if (!TryParseModernDictionary(out array))
                {
                    goto default;
                }

                break;

            case DictionaryContextType.UnexpectedListNode:
                if (_parserArgs.ValueNode is IListSourceNode listNode)
                {
                    _parserArgs.DiagnosticSink?.UNT2004_ListInsteadOfDictionary(ref _parserArgs, listNode, Type);
                }
                goto default;

            case DictionaryContextType.UnexpectedValueNode:
                if (_parserArgs.ValueNode is IValueSourceNode valueNode)
                {
                    _parserArgs.DiagnosticSink?.UNT2004_ValueInsteadOfDictionary(ref _parserArgs, valueNode, Type);
                }
                goto default;

            case DictionaryContextType.DefaultValue:
                if (_parserArgs.MissingValueBehavior != TypeParserMissingValueBehavior.FallbackToDefaultValue)
                {
                    goto case DictionaryContextType.NoValueGiven;
                }

                if (!TypeParsers.TryApplyMissingValueBehaviorToNullValue(ref _parserArgs, ref _evalContext, out Optional<EquatableArray<DictionaryPair<TValueType>>> value))
                {
                    arrayBox = null;
                    _value = null;
                    _hasValue = true;
                    return false;
                }

                array = value.HasValue ? value.Value.Array : null;
                break;

            case DictionaryContextType.NoValueGiven:
                _parserArgs.DiagnosticSink?.UNT2004_NoDictionary(ref _parserArgs, _parserArgs.ParentNode);
                goto default;

            default:
                arrayBox = null;
                _value = null;
                _hasValue = true;
                _parserArgs.Result = TypeParserResult.Failed;
                return false;
        }

        _value = array;
        _hasValue = true;
        arrayBox = array;
        return true;
    }

    private bool TryParseModernDictionary([NotNullWhen(true)] out DictionaryPair<TValueType>[]? array)
    {
        if (_parserArgs.ValueNode is not IDictionarySourceNode dictionaryNode)
        {
            array = null;
            return false;
        }

        ImmutableArray<ISourceNode> nodes = dictionaryNode.Children;
        int count = dictionaryNode.Count;
        CheckCount(count);
        if (count == 0)
        {
            array = Array.Empty<DictionaryPair<TValueType>>();
            _parserArgs.Result = TypeParserResult.Successful;
            return true;
        }

        DictionaryPair<TValueType>[] outArray = new DictionaryPair<TValueType>[count];
        bool allPassed = true;
        bool disableErrorIfAllNotPassed = false;
        int index = 0;

        IType<TKeyType> keyType = Type.KeyType;
        IType<TValueType> valueType = Type.ValueType;

        foreach (ISourceNode node in nodes)
        {
            if (node is not IPropertySourceNode property)
                continue;

            string key = property.Key;
            IAnyValueSourceNode? valueNode = property.Value;

            _parserArgs.ReferencedPropertySink?.AcceptReferencedProperty(property);

            Key = key;
            Index = index;

            if (_parserArgs.DiagnosticSink != null
                && Type.Options.RequireKeyType
                && !TryParseKey(keyType, property))
            {
                allPassed = false;
                disableErrorIfAllNotPassed = true;
            }

            _parserArgs.CreateSubTypeParserArgs(
                 out TypeParserArgs<TValueType> parseArgs,
                 valueNode,
                 property,
                 Type.ValueType,
                 LegacyExpansionFilter.Modern
            );

            if (!valueType.Parser.TryParse(ref parseArgs, ref _evalContext, out Optional<TValueType> parsedValue)
                || !parsedValue.TryGetValueOrNull(out TValueType? actualValue))
            {
                TValueType? defaultValue = default;
                if (Type.Options.DefaultValue != null)
                {
                    if (Type.Options.DefaultValue.TryEvaluateValue(out Optional<TValueType> gottenValue, ref _evalContext))
                    {
                        defaultValue = gottenValue.Value;
                    }
                }

                allPassed = false;
                outArray[index] = new DictionaryPair<TValueType>(key, defaultValue);
                ++index;
                continue;
            }

            outArray[index] = new DictionaryPair<TValueType>(key, actualValue);
            ++index;
        }

        if (!allPassed && disableErrorIfAllNotPassed)
        {
            _parserArgs.ShouldIgnoreFailureDiagnostic = true;
        }

        Key = string.Empty;
        Index = -1;

        if (!allPassed)
        {
            array = null;
            return false;
        }

        _parserArgs.Result = TypeParserResult.Successful;
        array = outArray;
        return true;
    }

    private bool TryParseKey(IType<TKeyType> keyType, IPropertySourceNode property)
    {
        // Optional<TKeyType> parsedKey;

        string key = property.Key;
        if (keyType.Equals(StringType.Instance))
        {
            // parsedKey = Unsafe.As<string, TKeyType>(ref key);
            return true;
        }

        ITypeParser<TKeyType> parser = keyType.Parser;
        if (parser is TypeConverterParser<TKeyType> { CanUseTypeConverterDirectly: true } typeConverterParser)
        {
            ITypeConverter<TKeyType> converter = typeConverterParser.TypeConverter;
            _parserArgs.CreateTypeConverterParseArgs(out TypeConverterParseArgs<TKeyType> parseArgs, keyType);

            parseArgs.ValueRange = property.Range;
            parseArgs.TextAsString = key;

            if (converter.TryParse(key, ref parseArgs, out _ /* TKeyType? keyValue */))
            {
                // parsedKey = keyValue;
                return true;
            }

            parseArgs.DiagnosticSink?.UNT2004_Generic(ref parseArgs, key, keyType);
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

            _parserArgs.CreateSubTypeParserArgs(out TypeParserArgs<TKeyType> parseArgs, fakeNode, _parserArgs.ParentNode, keyType, LegacyExpansionFilter.Modern);

            if (parser.TryParse(ref parseArgs, ref _evalContext, out _/* parsedKey */))
            {
                return true;
            }
        }

        // parsedKey = Optional<TKeyType>.Null;
        return false;
    }

    private void CheckCount(int ct)
    {
        int? minCt = Type.MinimumCount, maxCt = Type.MaximumCount;
        if (ct < minCt)
        {
            _parserArgs.DiagnosticSink?.UNT1024_Less(ref _parserArgs, _parserArgs.ParentNode, minCt.Value);
        }

        if (ct > maxCt)
        {
            _parserArgs.DiagnosticSink?.UNT1024_More(ref _parserArgs, _parserArgs.ParentNode, maxCt.Value);
        }
    }
}