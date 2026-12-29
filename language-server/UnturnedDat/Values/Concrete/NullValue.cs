using System;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values.Expressions;

namespace UnturnedDat.Data.Values;

/// <summary>
/// A <see langword="null"/> value of any type.
/// </summary>
/// <remarks>Uses <see cref="StringType"/> as its type, which shouldn't matter in most cases.</remarks>
public sealed class NullValue : IValue
{
    public static readonly NullValue Instance = new NullValue();

    static NullValue() { }
    private NullValue() { }

    public bool IsNull => true;

    /// <inheritdoc />
    public bool VisitConcreteValueUnsafe<TVisitor>(ref TVisitor visitor)
        where TVisitor : IValueVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        visitor.Accept(StringType.Instance, Optional<string>.Null);
        return true;
    }

    /// <inheritdoc />
    public bool VisitValueUnsafe<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
        where TVisitor : IValueVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        visitor.Accept(StringType.Instance, Optional<string>.Null);
        return true;
    }

    /// <inheritdoc />
    public void WriteToJson(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        writer.WriteNullValue();
    }

    /// <inheritdoc />
    public bool Equals(IValue? other)
    {
        return other is { IsNull: true };
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return obj is NullValue;
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return 1453913317;
    }

    bool IValue.TryCreateConcreteValue(ref FileEvaluationContext ctx, [NotNullWhen(true)] out IValue? value)
    {
        value = this;
        return true;
    }
}

/// <summary>
/// A <see langword="null"/> value of any strong type.
/// </summary>
public sealed class NullValue<T>(IType<T> type) : IValue<T>, IValueExpressionNode where T : IEquatable<T>
{
    /// <inheritdoc />
    public IType<T> Type { get; } = type;

    /// <inheritdoc />
    public bool IsNull => true;

    /// <inheritdoc />
    public bool TryGetConcreteValue(out Optional<T> value)
    {
        value = Optional<T>.Null;
        return true;
    }

    /// <inheritdoc />
    public bool TryEvaluateValue(out Optional<T> value, ref FileEvaluationContext ctx)
    {
        value = Optional<T>.Null;
        return true;
    }

    /// <inheritdoc />
    public bool VisitConcreteValueUnsafe<TVisitor>(ref TVisitor visitor)
        where TVisitor : IValueVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        visitor.Accept(Type, Optional<T>.Null);
        return true;
    }

    /// <inheritdoc />
    public bool VisitValueUnsafe<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
        where TVisitor : IValueVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        visitor.Accept(Type, Optional<T>.Null);
        return true;
    }

    public void WriteToJson(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        writer.WriteNullValue();
    }

    /// <inheritdoc />
    public bool Equals(IValue? other)
    {
        return other is { IsNull: true };
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return obj is NullValue<T> n && n.Type.Equals(Type);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return HashCode.Combine(601500687, Type);
    }

    bool IEquatable<IExpressionNode?>.Equals(IExpressionNode? other)
    {
        switch (other)
        {
            case null:
                return true;

            case IValue<T> strongValue:
                if (strongValue.IsNull)
                    return true;
                if (!strongValue.TryGetConcreteValue(out Optional<T> optVal))
                    return false;
                return !optVal.HasValue;

            case IValue value:
                if (value.IsNull)
                    return true;

                EqualityVisitor visitor;
                visitor.IsNull = false;
                value.VisitConcreteValueUnsafe(ref visitor);
                return visitor.IsNull;

            default:
                return false;
        }
    }

    private struct EqualityVisitor : IValueVisitor
    {
        public bool IsNull;

        public void Accept<TOtherValue>(IType<TOtherValue> type, Optional<TOtherValue> optVal)
            where TOtherValue : IEquatable<TOtherValue>
        {
            IsNull = !optVal.HasValue;
        }
    }

    bool IValue.TryCreateConcreteValue(ref FileEvaluationContext ctx, [NotNullWhen(true)] out IValue? value)
    {
        value = this;
        return true;
    }
}