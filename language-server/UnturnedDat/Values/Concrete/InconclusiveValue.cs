using System;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Values;

/// <summary>
/// A value which is inconclusive, meaning it couldn't be reliably calculated.
/// </summary>
/// <remarks>Usually this happens because of a disabled feature, such as bundle loading.</remarks>
public interface IInconclusiveValue : IValue
{
    /// <summary>
    /// The type of this value.
    /// </summary>
    IInconclusiveType Type { get; }
}

internal sealed class InconclusiveValue<TValue> : IInconclusiveValue, IValue<TValue>
    where TValue : IEquatable<TValue>
{
    public bool IsNull => true;

    public IType<TValue> Type => InconclusiveType<TValue>.Instance;

    public void WriteToJson(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        writer.WriteStartObject();

        writer.WriteString("$udat-type"u8, InconclusiveType<TValue>.Instance.Id);

        writer.WriteEndObject();
    }

    public bool Equals(IValue? other) => other is InconclusiveValue<TValue>;

    public override bool Equals(object? obj) => obj is InconclusiveValue<TValue>;

    public override int GetHashCode()
    {
        return HashCode.Combine(772068316, typeof(TValue));
    }

    public override string ToString()
    {
        return Properties.Resources.Type_Name_Inconclusive;
    }

    bool IValue.TryCreateConcreteValue(ref FileEvaluationContext ctx, [NotNullWhen(true)] out IValue? value)
    {
        value = this;
        return true;
    }

    bool IValue.VisitConcreteValueUnsafe<TVisitor>(ref TVisitor visitor)
    {
        visitor.Accept(Type, Optional<TValue>.Null);
        return true;
    }

    bool IValue.VisitValueUnsafe<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
    {
        visitor.Accept(Type, Optional<TValue>.Null);
        return true;
    }

    IInconclusiveType IInconclusiveValue.Type => InconclusiveType<TValue>.Instance;

    bool IValue<TValue>.TryGetConcreteValue(out Optional<TValue> value)
    {
        value = Optional<TValue>.Null;
        return true;
    }

    bool IValue<TValue>.TryEvaluateValue(out Optional<TValue> value, ref FileEvaluationContext ctx)
    {
        value = Optional<TValue>.Null;
        return true;
    }
}
