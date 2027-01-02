using System;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;

#pragma warning disable CS8500

namespace UnturnedDat.Data.Values;


/// <summary>
/// Extension methods relating to <see cref="ValueMetadata{T}"/>.
/// </summary>
public static class ValueMetadataExtensions
{
    /// <summary>
    /// Parses a value and visits the metadata for it.
    /// </summary>
    /// <typeparam name="TValue">The value of the given type.</typeparam>
    /// <param name="type">The type of <paramref name="value"/>.</param>
    /// <param name="value">The value to resolve.</param>
    /// <param name="ctx">Workspace context.</param>
    /// <param name="valueNode">The value node for which metadata is being created for, if any.</param>
    /// <param name="includes">Type of data to include.</param>
    /// <param name="metadataIsPopulated">Whether or not metadata was successfully populated with the requested info.</param>
    /// <returns>Whether or not the visitor was invoked with a valid value.</returns>
    public static ValueMetadata<TValue> CreateMetadata<TValue>(
        this IType<TValue> type,
        Optional<TValue> value,
        IAnyValueSourceNode? valueNode,
        ref FileEvaluationContext ctx,
        ValueMetadataIncludes includes,
        out bool metadataIsPopulated
    ) where TValue : IEquatable<TValue>
    {
        ValueMetadata<TValue> metadata = new ValueMetadata<TValue>(type, value);
        metadataIsPopulated = false;
        if (type is IValueMetadataProviderType<TValue> provider)
        {
            metadataIsPopulated = provider.PopulateMetadata(valueNode, ref ctx, metadata, includes);
        }
        else if (valueNode is IValueSourceNode
                 && type is IDatTypeWithStringParseableType<TValue> { StringParser: IValueMetadataProviderType<TValue> stringProvider })
        {
            metadataIsPopulated = stringProvider.PopulateMetadata(valueNode, ref ctx, metadata, includes);
        }
        return metadata;
    }

    /// <summary>
    /// Parses a value and visits the metadata for it.
    /// </summary>
    /// <typeparam name="TVisitor">A visitor type to accept the metadata.</typeparam>
    /// <param name="value">The value to resolve.</param>
    /// <param name="visitor">A visitor to accept the metadata.</param>
    /// <param name="valueNode">The node storing the value being checked for metadata.</param>
    /// <param name="ctx">Workspace context.</param>
    /// <param name="includes">Type of data to include.</param>
    /// <param name="metadataIsPopulated">Whether or not the metadata object given to the visitor was actually populated with data.</param>
    /// <returns>Whether or not the visitor was invoked with a valid value.</returns>
    public static bool TryVisitMetadata<TVisitor>(
        this IValue value,
        ref TVisitor visitor,
        IAnyValueSourceNode? valueNode,
        ref FileEvaluationContext ctx,
        ValueMetadataIncludes includes,
        out bool metadataIsPopulated
    ) where TVisitor : IValueMetadataVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        TVisitor fVisitor = visitor;
        bool r = value.TryVisitMetadataUnsafe(ref fVisitor, valueNode, ref ctx, includes, out metadataIsPopulated);
        visitor = fVisitor;
        return r;
    }

    /// <inheritdoc cref="TryVisitMetadata{TVisitor}"/>
    public static bool TryVisitMetadataUnsafe<TVisitor>(
        this IValue value,
        ref TVisitor visitor,
        IAnyValueSourceNode? valueNode,
        ref FileEvaluationContext ctx,
        ValueMetadataIncludes includes,
        out bool metadataIsPopulated
    ) where TVisitor : IValueMetadataVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
#if __USE_REF_STRUCTS
        scoped
#endif
            ValueParseVisitorForMetadata<TVisitor> metadataVisitor;
        metadataVisitor.Visited = false;
        metadataVisitor.GotMetadata = false;
        metadataVisitor.ValueNode = valueNode;
#if __USE_REF_STRUCTS
        metadataVisitor.Context = ref ctx;
#else
        metadataVisitor.Context = ctx;
#endif
        metadataVisitor.Includes = includes;
        unsafe
        {
            fixed (TVisitor* ptr = &visitor)
            {
                metadataVisitor.Visitor = ptr;
                value.VisitValueUnsafe(ref metadataVisitor, ref ctx);
            }
        }

        ctx = metadataVisitor.Context;

        metadataIsPopulated = metadataVisitor.GotMetadata;
        return metadataVisitor.Visited;
    }

    private unsafe
#if __USE_REF_STRUCTS
        ref
#endif
        struct ValueParseVisitorForMetadata<TVisitor> : IValueVisitor
        where TVisitor : IValueMetadataVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        public TVisitor* Visitor;
#if __USE_REF_STRUCTS

        public ref FileEvaluationContext Context;
#else
        public FileEvaluationContext Context;
#endif
        public IAnyValueSourceNode? ValueNode;
        public bool Visited;
        public bool GotMetadata;
        public ValueMetadataIncludes Includes;

        public void Accept<TValue>(IType<TValue> type, Optional<TValue> value)
            where TValue : IEquatable<TValue>
        {
            Visited = true;
            ValueMetadata<TValue> metadata = type.CreateMetadata(
                value,
                ValueNode,
                ref Context,
                Includes,
                out GotMetadata
            );
            Visitor->Accept(metadata, GotMetadata);
        }
    }
}

public interface IValueMetadataVisitor
{
    void Accept<T>(ValueMetadata<T> metadata, bool metadataIsPopulated)
        where T : IEquatable<T>;
}

/// <summary>
/// Created by types that implement <see cref="IValueMetadataProviderType{TValue}"/>.
/// </summary>
public class ValueMetadata<TValue>(IType<TValue> type, Optional<TValue> value)
    where TValue : IEquatable<TValue>
{
    public IType<TValue> Type { get; } = type;

    public Optional<TValue> Value { get; } = value;

    public string? DisplayName { get; set; }

    public QualifiedType DeclaringType { get; set; }

    public string? Variable { get; set; }

    public string? Description { get; set; }

    public UnturnedVersion Version { get; set; }

    public string? LinkUri { get; set; }

    public string? LinkName { get; set; }

    public bool IsDeprecated { get; set; }

    public bool IsExperimental { get; set; }

    public QualifiedType CorrespondingType { get; set; }

    public InlayHintMetadata? InlayHint { get; set; }

    public void CopyDetailsFrom<T>(ValueMetadata<T> metadata2)
        where T : IEquatable<T>
    {
        DisplayName = metadata2.DisplayName;
        DeclaringType = metadata2.DeclaringType;
        Variable = metadata2.Variable;
        Description = metadata2.Description;
        Version = metadata2.Version;
        LinkUri = metadata2.LinkUri;
        LinkName = metadata2.LinkName;
        IsDeprecated = metadata2.IsDeprecated;
        IsExperimental = metadata2.IsExperimental;
        CorrespondingType = metadata2.CorrespondingType;
        InlayHint = metadata2.InlayHint;
    }
}

public class InlayHintMetadata
{
    public required string Text { get; init; }
    public FilePosition Position { get; set; }
    public string? Description { get; set; }
    public string? MarkdownDescription { get; set; }
}

[Flags]
public enum ValueMetadataIncludes
{
    Details = 1,

    InlayHint = 2
}

#pragma warning restore CS8500