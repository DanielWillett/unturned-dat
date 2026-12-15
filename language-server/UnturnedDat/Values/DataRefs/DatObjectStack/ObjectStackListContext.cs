using System;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Values;

/// <summary>
/// Object stack context for a <see cref="ListType{TCountType,TElementType}"/>. Implemented by <see cref="ObjectStackListContext{TCountType,TElementType}"/>.
/// </summary>
public abstract class ObjectStackListContext : ObjectStackContext
{
    internal bool? IgnoreInvalidCountDiagnostic;
    internal IDictionarySourceNode? DefaultDictionary;

    /// <summary>
    /// The element index being parsed.
    /// </summary>
    public int Index { get; internal set; }

    /// <summary>
    /// The total number of elements to parse.
    /// </summary>
    public int Count { get; }
    
    /// <summary>
    /// The type of result being represented by ths context.
    /// </summary>
    public ListContextType ListContext { get; set; }

    private protected ObjectStackListContext(PropertyResolutionContext context, int index, int count, ListContextType listContext) : base(context)
    {
        ListContext = listContext;
        Index = index;
        Count = count;
    }

    /// <summary>
    /// Defines the type of result represented by a list context.
    /// </summary>
    public enum ListContextType
    {
        /// <summary>
        /// The list was given in the correct format.
        /// </summary>
        List,

        /// <summary>
        /// A single value was given instead of a full list.
        /// </summary>
        SingleValue,
        
        /// <summary>
        /// Using the default value for an excluded list.
        /// </summary>
        DefaultValue,

        /// <summary>
        /// A list was given a dictionary value when it expected a list.
        /// </summary>
        UnexpectedDictionaryNode,

        /// <summary>
        /// A legacy list was given a list node value when it expected to be using the legacy format.
        /// </summary>
        UnexpectedListNode,

        /// <summary>
        /// A list was given a value node which isn't a count or single value.
        /// </summary>
        UnexpectedValueNode,

        /// <summary>
        /// The count was invalid (i.e. it was negative or not a valid number).
        /// </summary>
        InvalidCount,

        /// <summary>
        /// There was no value given where a list or number was expected.
        /// </summary>
        NoValueGiven
    }

    /// <summary>
    /// Try to read the list value from this context. Only runs once, where further invocations are cached.
    /// </summary>
    /// <typeparam name="TElementType">The element type of the list.</typeparam>
    /// <param name="array">The parsed array. Keep in mind <see langword="null"/> values are valid even when <see langword="true"/> is returned.</param>
    /// <returns>Whether or not the array could be parsed.</returns>
    public bool TryParse<TElementType>(out TElementType[]? array)
        where TElementType : IEquatable<TElementType>
    {
        if (!TryParse(out Array? a))
        {
            array = null;
            return false;
        }

        TElementType[]? arr = a as TElementType[];
        if (a != null && arr == null)
        {
            array = null;
            return false;
        }

        array = arr;
        return true;
    }

    /// <inheritdoc cref="TryParse{TElementType}"/>
    public abstract bool TryParse(out Array? array);
}

/// <summary>
/// Object stack context for a <see cref="ListType{TCountType,TElementType}"/>.
/// </summary>
public sealed class ObjectStackListContext<TCountType, TElementType> : ObjectStackListContext
    where TCountType : IEquatable<TCountType>
    where TElementType : IEquatable<TElementType>
{
    private TElementType[]? _value;
    private bool _hasValue;

    private TypeParserArgs<EquatableArray<TElementType>> _parserArgs;
    private FileEvaluationContext _evalContext;

    /// <summary>
    /// The list type being parsed.
    /// </summary>
    public ListType<TCountType, TElementType> Type { get; }

    internal ObjectStackListContext(
        PropertyResolutionContext context,
        int index,
        int count,
        ListType<TCountType, TElementType> type,
        ref TypeParserArgs<EquatableArray<TElementType>> args,
        ref FileEvaluationContext evalContext,
        ListContextType listContext)
        : base(context, index, count, listContext)
    {
        _parserArgs = args;
        _evalContext = evalContext;
        Type = type;
    }

    internal void ApplyEvaluationContextChanges(ref FileEvaluationContext ctx, ref TypeParserArgs<EquatableArray<TElementType>> args)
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

        TElementType[]? array;

        bool modern = (Type.Options.Mode & ListMode.Modern) != 0 && _parserArgs.KeyFilter != LegacyExpansionFilter.Legacy;

        switch (ListContext)
        {
            case ListContextType.SingleValue:
                if (!(Context == PropertyResolutionContext.Legacy
                        ? TryParseLegacySingleValue(out array)
                        : TryParseModernSingleValue(out array)))
                {
                    goto default;
                }

                break;

            case ListContextType.DefaultValue:
                if (_parserArgs.MissingValueBehavior != TypeParserMissingValueBehavior.FallbackToDefaultValue)
                {
                    goto case ListContextType.NoValueGiven;
                }

                if (!TypeParsers.TryApplyMissingValueBehaviorToNullValue(ref _parserArgs, ref _evalContext, out Optional<EquatableArray<TElementType>> value))
                {
                    arrayBox = null;
                    _value = null;
                    _hasValue = true;
                    return false;
                }

                array = value.HasValue ? value.Value.Array : null;
                break;

            case ListContextType.UnexpectedDictionaryNode:
                if (_parserArgs.ValueNode is IDictionarySourceNode dict)
                {
                    if (!modern)
                        _parserArgs.DiagnosticSink?.UNT2004_DictionaryInsteadOfValue(ref _parserArgs, dict, Type);
                    else
                        _parserArgs.DiagnosticSink?.UNT2004_DictionaryInsteadOfList(ref _parserArgs, dict, Type);
                }

                goto default;

            case ListContextType.UnexpectedListNode:
                if (_parserArgs.ValueNode is IListSourceNode list)
                {
                    _parserArgs.DiagnosticSink?.UNT2004_ListInsteadOfValue(ref _parserArgs, list, Type);
                }

                goto default;

            case ListContextType.List:
                if (!(Context == PropertyResolutionContext.Legacy
                        ? TryParseLegacyList(out array)
                        : TryParseModernList(out array)))
                {
                    goto default;
                }

                break;

            case ListContextType.UnexpectedValueNode:
                if (_parserArgs.ValueNode is IValueSourceNode valueNode)
                {
                    _parserArgs.DiagnosticSink?.UNT2004_ValueInsteadOfList(ref _parserArgs, valueNode, Type);
                }

                goto default;

            case ListContextType.InvalidCount:
                if (_parserArgs.ValueNode is IValueSourceNode countNode)
                {
                    switch (IgnoreInvalidCountDiagnostic)
                    {
                        case false:
                            _parserArgs.DiagnosticSink?.UNT2004_Generic(ref _parserArgs, countNode.Value, (IType?)Type.CountType ?? Int32Type.Instance);
                            break;
                        case null:
                            _parserArgs.DiagnosticSink?.UNT1024_Less(ref _parserArgs, _parserArgs.ParentNode, 0);
                            break;
                    }
                }

                goto default;

            case ListContextType.NoValueGiven:
                if ((Type.Options.Mode & ListMode.LegacyList) == ListMode.LegacyList)
                    _parserArgs.DiagnosticSink?.UNT2004_NoValue(ref _parserArgs, _parserArgs.ParentNode);
                else
                    _parserArgs.DiagnosticSink?.UNT2004_NoList(ref _parserArgs, _parserArgs.ParentNode);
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

    private bool TryParseLegacySingleValue(out TElementType[]? array)
    {
        string? singlePropertyName = Type.Options.LegacySingleKey;
        if (string.IsNullOrEmpty(singlePropertyName))
            singlePropertyName = Type.Options.LegacySingularKey;

        if (string.IsNullOrEmpty(singlePropertyName))
        {
            if (_parserArgs.ParentNode is IPropertySourceNode property)
            {
                singlePropertyName = property.Key;
            }
            else
            {
                singlePropertyName = _parserArgs.Property?.Key ?? string.Empty;
            }

            // trim 's' from end by default
            if (singlePropertyName.Length > 1 && singlePropertyName[^1] is 's' or 'S')
            {
                singlePropertyName = singlePropertyName[..^1];
            }
        }

        if (_parserArgs.ParentNode is IPropertySourceNode { Parent: IDictionarySourceNode dictionary }
            && dictionary.TryGetProperty(singlePropertyName, out IPropertySourceNode? singularProperty))
        {
            _parserArgs.ReferencedPropertySink?.AcceptReferencedProperty(singularProperty);

            IType<TElementType> subType = Type.ElementType;

            _parserArgs.CreateSubTypeParserArgs(out TypeParserArgs<TElementType> parseArgs, singularProperty.Value, _parserArgs.ParentNode, subType, LegacyExpansionFilter.Modern);

            if (!subType.Parser.TryParse(ref parseArgs, ref _evalContext, out Optional<TElementType> element))
            {
                if (!parseArgs.ShouldIgnoreFailureDiagnostic)
                    _parserArgs.DiagnosticSink?.UNT2004_Generic(ref _parserArgs, singularProperty.Value == null ? "-" : singularProperty.Value.ToString()!, subType);
                _parserArgs.Result = TypeParserResult.Failed;
            }
            else if (!element.HasValue)
            {
                array = null;
                _parserArgs.Result = TypeParserResult.Successful;
                return true;
            }
            else
            {
                array = new TElementType[1];
                array[0] = element.Value;
                _parserArgs.Result = TypeParserResult.Successful;
                return true;
            }
        }

        _parserArgs.Result = TypeParserResult.Failed;
        array = null;
        return false;
    }

    private bool TryParseModernSingleValue(out TElementType[]? array)
    {
        _parserArgs.CreateSubTypeParserArgs(out TypeParserArgs<TElementType> parseArgs, _parserArgs.ValueNode, _parserArgs.ParentNode, Type.ElementType, LegacyExpansionFilter.Modern);

        if (!Type.ElementType.Parser.TryParse(ref parseArgs, ref _evalContext, out Optional<TElementType> element))
        {
            if (!parseArgs.ShouldIgnoreFailureDiagnostic)
            {
                string valueStr = _parserArgs.ValueNode switch
                {
                    IValueSourceNode v => v.Value,
                    not null => _parserArgs.ValueNode.ToString()!,
                    _ => "null"
                };
                _parserArgs.DiagnosticSink?.UNT2004_Generic(ref _parserArgs, valueStr, Type.ElementType);
            }

            array = null;
            return false;
        }

        if (!element.HasValue)
        {
            array = null;
            _parserArgs.Result = TypeParserResult.Successful;
            return true;
        }

        array = new TElementType[1];
        array[0] = element.Value;
        _parserArgs.Result = TypeParserResult.Successful;
        return true;
    }

    private bool TryParseModernList([NotNullWhen(true)] out TElementType[]? array)
    {
        if (_parserArgs.ValueNode is not IListSourceNode listNode)
        {
            array = null;
            return false;
        }

        int ct = listNode.Count;
        CheckCount(ref ct, ref _parserArgs);

        if (ct == 0)
        {
            array = Array.Empty<TElementType>();
            _parserArgs.Result = TypeParserResult.Successful;
            return true;
        }

        IType<TElementType> subType = Type.ElementType;

        array = new TElementType[ct];
        int index = 0;
        ImmutableArray<ISourceNode> values = listNode.Children;
        ct = Math.Min(values.Length, ct);

        bool allFailed = true;
        for (int i = 0; i < ct; ++i)
        {
            Index = index;
            ISourceNode node = values[i];
            if (node is not IAnyValueSourceNode v)
                continue;

            _parserArgs.CreateSubTypeParserArgs(out TypeParserArgs<TElementType> elementParseArgs, v, listNode, subType, LegacyExpansionFilter.Modern);

            if (!subType.Parser.TryParse(ref elementParseArgs, ref _evalContext, out Optional<TElementType> elementType) || !elementType.HasValue)
            {
                if (!elementParseArgs.ShouldIgnoreFailureDiagnostic)
                {
                    elementParseArgs.DiagnosticSink?.UNT2004_Generic(ref elementParseArgs, v.ToString()!, subType);
                }
            }
            else
            {
                array[index] = elementType.Value;
                if (Type.Options.RequireUniqueValues)
                {
                    CheckUniqueValue(ref elementParseArgs, listNode, array, index);
                }

                ++index;
                allFailed = false;
            }
        }

        Index = -1;

        if (!allFailed)
            _parserArgs.Result = TypeParserResult.Successful;

        return allFailed;
    }

    private bool TryParseLegacyList([NotNullWhen(true)] out TElementType[]? array)
    {
        string? singularPropertyName = Type.Options.LegacySingularKey;

        if (string.IsNullOrEmpty(singularPropertyName))
        {
            if (_parserArgs.ParentNode is IPropertySourceNode property)
            {
                singularPropertyName = property.Key;
            }
            else
            {
                singularPropertyName = SourceNodeExtensions.CombineKeys(
                    _parserArgs.BaseKey,
                    _parserArgs.Property?.GetFirstKey(LegacyExpansionFilter.Legacy) ?? string.Empty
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
            singularPropertyName = SourceNodeExtensions.CombineKeys(_parserArgs.BaseKey, singularPropertyName);
        }

        IDictionarySourceNode? dictionaryNode = Type.Options.ElementContext switch
        {
            SpecPropertyContext.Localization or SpecPropertyContext.CrossReferenceLocalization
                => _parserArgs.ParentNode.File is IAssetSourceFile asset
                    ? asset.GetDefaultLocalizationFile(_evalContext.Services)
                    : DefaultDictionary,

            SpecPropertyContext.Property or SpecPropertyContext.CrossReferenceProperty
                => _parserArgs.ParentNode.File is ILocalizationSourceFile lcl
                    ? lcl.Asset
                    : DefaultDictionary,

            _ => DefaultDictionary
        };

        IValueSourceNode? valueNode = _parserArgs.ValueNode as IValueSourceNode;
        if (dictionaryNode == null)
        {
            _parserArgs.DiagnosticSink?.UNT2004_MissingFile(ref _parserArgs, (ISourceNode?)valueNode ?? _parserArgs.ParentNode);
            array = null;
            return false;
        }

        int count = Count;
        CheckCount(ref count, ref _parserArgs);

        if (count == 0)
        {
            array = Array.Empty<TElementType>();
            _parserArgs.Result = TypeParserResult.Successful;
            return true;
        }

        IType<TElementType> subType = Type.ElementType;

        array = new TElementType[Count];
        bool allFailed = true;

        for (int i = 0; i < Count; ++i)
        {
            Index = i;
            string newKey = CreateLegacyKey(singularPropertyName, i);
            bool needsDefault = false, wasIncluded = false;

            if (!dictionaryNode.TryGetProperty(newKey, out IPropertySourceNode? property)
                && subType.TrimmingBehavior <= PropertySearchTrimmingBehavior.CreatesSiblingPropertiesInSameFile)
            {
                if (!Type.Options.LegacyNoWarnOnMissingElement)
                    _parserArgs.DiagnosticSink?.UNT1007(ref _parserArgs, (ISourceNode?)valueNode ?? _parserArgs.ParentNode, newKey);
                needsDefault = true;
            }
            else
            {
                wasIncluded = true;
                TypeParserArgs<TElementType> elementParseArgs;
                if (property != null)
                {
                    _parserArgs.ReferencedPropertySink?.AcceptReferencedProperty(property);
                    _parserArgs.CreateSubTypeParserArgs(out elementParseArgs, property.Value, property, subType, LegacyExpansionFilter.Either);
                }
                else
                {
                    _parserArgs.CreateSubTypeParserArgs(out elementParseArgs, null, dictionaryNode, subType, LegacyExpansionFilter.Legacy);
                    elementParseArgs.BaseKey = newKey;
                }

                if (!subType.Parser.TryParse(ref elementParseArgs, ref _evalContext, out Optional<TElementType> elementType) || !elementType.HasValue)
                {
                    if (!elementParseArgs.ShouldIgnoreFailureDiagnostic)
                    {
                        elementParseArgs.DiagnosticSink?.UNT2004_Generic(ref elementParseArgs, property?.Value == null ? "-" : property.Value.ToString()!, subType);
                    }

                    needsDefault = true;
                }
                else
                {
                    array[i] = elementType.Value;
                    if (Type.Options.RequireUniqueValues)
                    {
                        CheckUniqueValue(ref elementParseArgs, (ISourceNode?)valueNode ?? _parserArgs.ParentNode, array, i);
                    }
                    allFailed = false;
                }
            }

            if (!needsDefault)
                continue;

            IValue<TElementType>? defaultValue = wasIncluded
                ? Type.Options.LegacyIncludedDefaultElementTypeValue ?? Type.Options.LegacyDefaultElementTypeValue
                : Type.Options.LegacyDefaultElementTypeValue;

            if (defaultValue == null)
                continue;

            DefaultValueVisitor v;
            v.Array = array;
            v.Index = i;
            defaultValue.VisitValue(ref v, ref _evalContext);
        }

        Index = -1;

        if (!allFailed)
            _parserArgs.Result = TypeParserResult.Successful;

        return allFailed;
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
        if (Type.Options.SkipUnderscoreInLegacyKey || (baseKey.Length > 0 && baseKey[^1] == '_'))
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
        if (Type.Options.SkipUnderscoreInLegacyKey)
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

    private void CheckCount(ref int ct, ref TypeParserArgs<EquatableArray<TElementType>> args)
    {
        int? minCt = Type.MinimumCount, maxCt = Type.MaximumCount;
        if (ct < minCt)
        {
            args.DiagnosticSink?.UNT1024_Less(ref args, args.ParentNode, minCt.Value);
        }

        if (ct > maxCt)
        {
            args.DiagnosticSink?.UNT1024_More(ref args, args.ParentNode, maxCt.Value);
            ct = maxCt.Value;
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
}