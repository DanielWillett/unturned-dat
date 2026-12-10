using System;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Types;

/// <summary>
/// A type that holds a value which is considered 'inconclusive' for some reason.
/// </summary>
public interface IInconclusiveType : IType;

/// <inheritdoc cref="IInconclusiveType"/>
public sealed class InconclusiveType<TValue> : IInconclusiveType, IType<TValue>
    where TValue : IEquatable<TValue>
{
    private static readonly InconclusiveValue<TValue> ValueIntl = new InconclusiveValue<TValue>();

    /// <summary>
    /// Singleton instance of <see cref="InconclusiveType"/>.
    /// </summary>
    public static InconclusiveType<TValue> Instance { get; } = new InconclusiveType<TValue>();

    /// <summary>
    /// Singleton instance of <see cref="InconclusiveType"/>.
    /// </summary>
    public static IInconclusiveValue Value => ValueIntl;

    static InconclusiveType() { }
    private InconclusiveType() { }

    /// <inheritdoc />
    public PropertySearchTrimmingBehavior TrimmingBehavior => PropertySearchTrimmingBehavior.ExactPropertyOnly;

    /// <inheritdoc />
    public string Id => "Inconclusive";

    /// <inheritdoc />
    public string DisplayName => Resources.Type_Name_Inconclusive;

    /// <inheritdoc />
    public ITypeParser<TValue> Parser => TypeParsers.Get<TValue>();

    /// <inheritdoc />
    public void Visit<TVisitor>(ref TVisitor visitor)
        where TVisitor : ITypeVisitor
#if NET9_0_OR_GREATER
        , allows ref struct
#endif
    { }

    /// <inheritdoc />
    public void WriteToJson(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        writer.WriteStringValue(Id);
    }

    /// <inheritdoc />
    public bool Equals(IPropertyType? other)
    {
        return other is InconclusiveType<TValue>;
    }

    public override bool Equals(object? obj) => obj is InconclusiveType<TValue>;

    public override int GetHashCode()
    {
        return HashCode.Combine(872634516, typeof(TValue));
    }

    bool IPropertyType.TryGetConcreteType([NotNullWhen(true)] out IType? type)
    {
        type = this;
        return true;
    }
    bool IPropertyType.TryEvaluateType([NotNullWhen(true)] out IType? type, ref FileEvaluationContext ctx)
    {
        type = this;
        return true;
    }
    bool IEquatable<IType?>.Equals(IType? other)
    {
        return Equals(other);
    }

    IValue<TValue> IType<TValue>.CreateValue(Optional<TValue> value)
    {
        return ValueIntl;
    }
}