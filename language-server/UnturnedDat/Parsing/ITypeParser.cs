using System;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Parsing;

/// <summary>
/// Type parsers are used to read values from <see cref="IAnyValueSourceNode"/> nodes.
/// </summary>
/// <typeparam name="T">The type being parsed.</typeparam>
public interface ITypeParser<T> where T : IEquatable<T>
{
    /// <summary>
    /// Attempt to parse this value from a source node.
    /// </summary>
    /// <param name="args">Other arguments passed to all parsers.</param>
    /// <param name="ctx">Workspace context.</param>
    /// <param name="value">The parsed value wrapped in an <see cref="Optional{T}"/> object.</param>
    /// <returns>Whether or not the value could be parsed successfully.</returns>
    bool TryParse(ref TypeParserArgs<T> args, ref FileEvaluationContext ctx, out Optional<T> value);

    /// <summary>
    /// Attempts to read a value of this type from a <see cref="Utf8JsonReader"/>.
    /// </summary>
    bool TryReadValueFromJson<TDataRefReadContext>(
        in JsonElement json,
        out Optional<T> value,
        IType<T> valueType,
        ref TDataRefReadContext dataRefContext
    ) where TDataRefReadContext : IDataRefReadContext?;

    /// <summary>
    /// Write a value to a <see cref="Utf8JsonWriter"/>.
    /// </summary>
    void WriteValueToJson(Utf8JsonWriter writer, T value, IType<T> valueType, JsonSerializerOptions options);
}

/// <summary>
/// Variation of <see cref="ITypeParser{T}"/> that has the ability to load context and invoke a callback with that context.
/// </summary>
/// <typeparam name="T">The type being parsed.</typeparam>
public interface IContextualTypeParser<T> : ITypeParser<T> where T : IEquatable<T>
{
    /// <summary>
    /// Visits the static context of a value's parse stack, such as <see cref="DatObjectStack"/>.
    /// </summary>
    /// <remarks>The visitor may be invoked multiple times in cases where there may be multiple ways to parse a value. To break, assign any value to <see cref="TypeParserArgs{T}.Result"/>.</remarks>
    /// <param name="args">Other arguments passed to all parsers.</param>
    /// <param name="ctx">Workspace context.</param>
    /// <param name="visitor">Object which <see cref="IContextualTypeParserVisitor.Accept"/> will be called on.</param>
    /// <returns>Whether or not the visitor was invoked.</returns>
    bool VisitContext<TVisitor>(ref TypeParserArgs<T> args, ref FileEvaluationContext ctx, ref TVisitor visitor)
        where TVisitor : IContextualTypeParserVisitor<T>
#if NET9_0_OR_GREATER
        , allows ref struct
#endif
    ;
}

/// <summary>
/// Visitor that accepts context from <see cref="IContextualTypeParser{T}.VisitContext"/>.
/// </summary>
public interface IContextualTypeParserVisitor<T>
    where T : IEquatable<T>
{
    /// <summary>
    /// Called by <see cref="IContextualTypeParser{T}.VisitContext"/> to run code with static context.
    /// </summary>
    /// <param name="args">Other arguments passed to all parsers.</param>
    /// <param name="context">Workspace context.</param>
    /// <param name="stackContext">
    /// The context that was used to call this visitor, if any.
    /// This will be <see langword="null"/> when parsing values that don't create a context like strings or basic built-in objects like vectors.
    /// </param>
    void Accept(ref TypeParserArgs<T> args, ref FileEvaluationContext context, ObjectStackContext? stackContext);
}

/// <summary>
/// Extension members for <see cref="ITypeParser{T}"/>.
/// </summary>
public static class TypeParserExtensions
{
    extension<T>(ITypeParser<T> typeParser) where T : IEquatable<T>
    {
        /// <summary>
        /// Attempts to read a value of this type from a <see cref="Utf8JsonReader"/>.
        /// </summary>
        public bool TryReadValueFromJson(
            in JsonElement json,
            out Optional<T> value,
            IType<T> valueType)
        {
            DataRefs.NilDataRefContext c;
            return typeParser.TryReadValueFromJson(in json, out value, valueType, ref c);
        }

        /// <summary>
        /// Visits the static context of a value's parse stack, such as <see cref="DatObjectStack"/>.
        /// </summary>
        /// <remarks>The visitor will always be invoked, even on parsers without context.</remarks>
        /// <param name="args">Other arguments passed to all parsers.</param>
        /// <param name="ctx">Workspace context.</param>
        /// <param name="visitor">Object which <see cref="IContextualTypeParserVisitor{TState}.Accept"/> will be called on.</param>
        public void VisitContext<TVisitor>(ref TypeParserArgs<T> args, ref FileEvaluationContext ctx, ref TVisitor visitor)
            where TVisitor : IContextualTypeParserVisitor<T>
#if NET9_0_OR_GREATER
            , allows ref struct
#endif
        {
            bool invoked = false;
            if (typeParser is IContextualTypeParser<T> ctxParser)
            {
                invoked = ctxParser.VisitContext(ref args, ref ctx, ref visitor);
            }

            if (!invoked)
            {
                visitor.Accept(ref args, ref ctx, null);
            }
        }
    }
}

/// <summary>
/// Arguments passed to all implementations of <see cref="ITypeParser{T}.TryParse"/>.
/// </summary>
public struct TypeParserArgs<T> : IDiagnosticProvider where T : IEquatable<T>
{
    /// <summary>
    /// The value node being parsed.
    /// </summary>
    public required IAnyValueSourceNode? ValueNode;

    /// <summary>
    /// The parent of the node being parsed. If the property doesn't exist this will be a dictionary and value will be null.
    /// </summary>
    public required IParentSourceNode ParentNode;

    /// <summary>
    /// The type being parsed.
    /// </summary>
    public required IType<T> Type;

    /// <summary>
    /// The result of the parse operation.
    /// </summary>
    public TypeParserResult Result;

    /// <summary>
    /// Used to report diagnostics encountered when parsing. Ignored if <see langword="null"/>.
    /// </summary>
    public IDiagnosticSink? DiagnosticSink;

    /// <summary>
    /// Used to report undefined properties that are being used by this parser.
    /// </summary>
    public IReferencedPropertySink? ReferencedPropertySink;

    /// <summary>
    /// Set to <see langword="true"/> when a diagnostic is reported by a parser,
    /// meaning the fallback 'failed to parse' diagnostic shouldn't be emitted.
    /// </summary>
    public bool ShouldIgnoreFailureDiagnostic;

    /// <summary>
    /// The filter currently active based on the key used.
    /// </summary>
    public LegacyExpansionFilter KeyFilter;

    /// <summary>
    /// The behavior parsers should follow when a value is not provided but one is expected.
    /// </summary>
    public TypeParserMissingValueBehavior MissingValueBehavior;

    /// <summary>
    /// The property being read for.
    /// </summary>
    public DatProperty? Property;

    /// <summary>
    /// The base key of the parse operation. For example, this may be helpful in the following situation:
    /// <code>
    /// Turrets 2
    ///
    /// # Turrets[0].BaseKey = "Turret_0"
    /// Turret_0_Seat_Index 0
    /// Turret_0_Item_ID 38383
    /// 
    /// # Turrets[1].BaseKey = "Turret_1"
    /// Turret_1_Seat_Index 1
    /// Turret_1_Item_ID 38307
    /// </code>
    /// </summary>
    /// <remarks>
    /// This doesn't have to be set if it can be assumed from the parent node.
    /// </remarks>
    public string? BaseKey;

    DatProperty? IDiagnosticProvider.Property => Property;

    internal ISourceNode ReferenceNode => (ISourceNode?)ValueNode ?? ParentNode;

    /// <summary>
    /// Attempts to figure out the base key of the operation from the given information.
    /// </summary>
    public bool TryGetBaseKey([NotNullWhen(true)] out string? baseKey)
    {
        if (BaseKey != null)
        {
            baseKey = BaseKey;
            return true;
        }

        if (ParentNode is IPropertySourceNode prop)
        {
            baseKey = prop.Key;
            return true;
        }

        if (Property != null)
        {
            baseKey = Property.Key;
            return true;
        }

        baseKey = null;
        return false;
    }

    /// <summary>
    /// Creates <see cref="TypeParserArgs{TElementType}"/> used to parse sub-values, such as the elements in a list.
    /// </summary>
    /// <typeparam name="TElementType"></typeparam>
    /// <param name="args">Arguments to pass to <see cref="ITypeParser{T}.TryParse"/>.</param>
    /// <param name="valueNode">The node of the value being parsed.</param>
    /// <param name="parentNode">The parent node of the value being parsed.</param>
    /// <param name="type">The type of value being parsed.</param>
    public void CreateSubTypeParserArgs<TElementType>(
        [UnscopedRef] out TypeParserArgs<TElementType> args,
        IAnyValueSourceNode? valueNode,
        IParentSourceNode parentNode,
        IType<TElementType> type,
        LegacyExpansionFilter filter)
        where TElementType : IEquatable<TElementType>
    {
        args.ValueNode = valueNode;
        args.ParentNode = parentNode;
        args.Type = type;
        args.ShouldIgnoreFailureDiagnostic = false;
        args.DiagnosticSink = DiagnosticSink;
        args.ReferencedPropertySink = ReferencedPropertySink;
        args.KeyFilter = filter;
        args.Property = Property;
        args.MissingValueBehavior = MissingValueBehavior;
        args.Result = TypeParserResult.Failed;
        args.BaseKey = null;
    }

    /// <summary>
    /// Creates <see cref="TypeConverterParseArgs{T}"/> to read from <see cref="ValueNode"/>.
    /// </summary>
    /// <param name="parseArgs">Arguments to pass to <see cref="ITypeConverter{T}.TryParse"/>.</param>
    /// <param name="text">The text being read.</param>
    public void CreateTypeConverterParseArgs([UnscopedRef] out TypeConverterParseArgs<T> parseArgs, string? text = null)
    {
        parseArgs.Type = Type;
        parseArgs.DiagnosticSink = DiagnosticSink;
        parseArgs.ShouldIgnoreFailureDiagnostic = false;
        parseArgs.ValueRange = ValueNode?.Range ?? ParentNode.Range;
        parseArgs.TextAsString = text;
        parseArgs.Property = Property;
        parseArgs.ValueNode = ValueNode as IValueSourceNode;
    }

    /// <summary>
    /// Creates <see cref="TypeConverterParseArgs{T}"/> to read from <see cref="ValueNode"/>.
    /// </summary>
    /// <param name="parseArgs">Arguments to pass to <see cref="ITypeConverter{T}.TryParse"/>.</param>
    /// <param name="text">The text being read.</param>
    public void CreateTypeConverterParseArgsWithoutDiagnostics([UnscopedRef] out TypeConverterParseArgs<T> parseArgs, string? text = null)
    {
        parseArgs.Type = Type;
        parseArgs.DiagnosticSink = null;
        parseArgs.ShouldIgnoreFailureDiagnostic = false;
        parseArgs.ValueRange = ValueNode?.Range ?? ParentNode.Range;
        parseArgs.TextAsString = text;
        parseArgs.Property = Property;
        parseArgs.ValueNode = ValueNode as IValueSourceNode;
    }

    /// <summary>
    /// Creates <see cref="TypeConverterParseArgs{TElementType}"/> to read from <see cref="ValueNode"/> as another type.
    /// </summary>
    /// <param name="parseArgs">Arguments to pass to <see cref="ITypeConverter{TElementType}.TryParse"/>.</param>
    /// <param name="text">The text being read.</param>
    public void CreateTypeConverterParseArgs<TElementType>([UnscopedRef] out TypeConverterParseArgs<TElementType> parseArgs, IType<TElementType> type, string? text = null)
        where TElementType : IEquatable<TElementType>
    {
        parseArgs.Type = type;
        parseArgs.DiagnosticSink = DiagnosticSink;
        parseArgs.ShouldIgnoreFailureDiagnostic = false;
        parseArgs.ValueRange = ValueNode?.Range ?? ParentNode.Range;
        parseArgs.TextAsString = text;
        parseArgs.Property = Property;
        parseArgs.ValueNode = ValueNode as IValueSourceNode;
    }

    /// <summary>
    /// Creates <see cref="TypeConverterParseArgs{TElementType}"/> to read from <see cref="ValueNode"/> as another type.
    /// </summary>
    /// <param name="parseArgs">Arguments to pass to <see cref="ITypeConverter{TElementType}.TryParse"/>.</param>
    /// <param name="text">The text being read.</param>
    public void CreateTypeConverterParseArgsWithoutDiagnostics<TElementType>([UnscopedRef] out TypeConverterParseArgs<TElementType> parseArgs, IType<TElementType> type, string? text = null)
        where TElementType : IEquatable<TElementType>
    {
        parseArgs.Type = type;
        parseArgs.DiagnosticSink = null;
        parseArgs.ShouldIgnoreFailureDiagnostic = false;
        parseArgs.ValueRange = ValueNode?.Range ?? ParentNode.Range;
        parseArgs.TextAsString = text;
        parseArgs.Property = Property;
        parseArgs.ValueNode = ValueNode as IValueSourceNode;
    }

    public FileRange GetRangeAndRegisterDiagnostic()
    {
        ShouldIgnoreFailureDiagnostic = true;
        return ValueNode?.Range ?? ParentNode.Range;
    }

    public FileRange GetRange()
    {
        return ValueNode?.Range ?? ParentNode.Range;
    }

    public void RegisterFailureDiagnostic()
    {
        ShouldIgnoreFailureDiagnostic = true;
    }
}

/// <summary>
/// Defines how <see cref="ITypeParser{T}"/> implementations should behave when a value or property node is missing.
/// </summary>
public enum TypeParserMissingValueBehavior
{
    /// <summary>
    /// Errors if the property or it's value is missing.
    /// </summary>
    ErrorIfValueOrPropertyNotProvided,

    /// <summary>
    /// Errors only if the value is missing, not if the property is missing.
    /// <para>
    /// If the property is missing, the <see cref="DatProperty.DefaultValue"/> will be returned instead.
    /// </para>
    /// </summary>
    ErrorOnlyIfValueNotProvided,

    /// <summary>
    /// The <see cref="DatProperty.IncludedDefaultValue"/> or <see cref="DatProperty.DefaultValue"/> will be returned if the value or property are missing.
    /// </summary>
    FallbackToDefaultValue
}

/// <summary>
/// Defines the result of a type parser operation (did it use the default value? included default value? etc).
/// </summary>
public enum TypeParserResult
{
    /// <summary>
    /// Failed to parse a value or use a fallback value.
    /// </summary>
    Failed,

    /// <summary>
    /// Failed to use default value because one wasn't defined.
    /// </summary>
    UsedDefaultValueNoneAvailable,

    /// <summary>
    /// Failed to use included default value because neither default value option was defined.
    /// </summary>
    UsedIncludedDefaultValueNoneAvailable,

    /// <summary>
    /// Parsed a value from the provided node.
    /// </summary>
    Successful,

    /// <summary>
    /// Used the default value.
    /// </summary>
    UsedDefaultValue,

    /// <summary>
    /// Used the included default value or normal default value if inculded wasn't defined.
    /// <para>
    /// Note that this may be used even if there isn't a defined included default value,
    /// meaning it just used the normal default value.
    /// </para>
    /// </summary>
    UsedIncludedDefaultValue
}