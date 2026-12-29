using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values.Expressions;

namespace UnturnedDat.Data.Values;

/// <summary>
/// A weakly-typed reference to a property within the same file as the referencing property.
/// </summary>
public class LocalPropertyReferenceValue : IPropertyReferenceValue
{
    private PropertyReference _propertyReference;

    /// <inheritdoc />
    public ref readonly PropertyReference Reference => ref _propertyReference;

    /// <inheritdoc />
    public DatProperty Property { get; }

    /// <inheritdoc />
    public DatProperty Owner { get; }

    public LocalPropertyReferenceValue(in PropertyReference pref, DatProperty owner, DatProperty property)
    {
        if (pref.IsCrossReference)
            throw new ArgumentException("Expected non-cross-reference property reference.", nameof(pref));

        Owner = owner;
        _propertyReference = pref;
        Property = property;
    }

    /// <inheritdoc />
    public bool TryCreateConcreteValue(ref FileEvaluationContext ctx, [NotNullWhen(true)] out IValue? value)
    {
        return CreateValueVisitor.TryCreateFromValue(this, ref ctx, out value);
    }

    /// <inheritdoc />
    public void WriteToJson(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        _propertyReference.WriteToJson(writer);
    }

    public bool VisitValueUnsafe<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
        where TVisitor : IValueVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        // shouldn't happen in LocalPropertyReference
        if (_propertyReference.IsCrossReference)
            return false;

        if (!PropertyReference.TryFindPropertyOwnerFromContext(Property, out ObjectStackObjectContext? context))
        {
            return Property.VisitValueUnsafe(
                ref visitor,
                ref ctx,
                _propertyReference.Breadcrumbs,
                missingValueBahvior: TypeParserMissingValueBehavior.FallbackToDefaultValue
            );
        }

        if (context == null)
        {
            ctx.CreateRootContext(out FileEvaluationContext rootCtx);
            return Property.VisitValueUnsafe(
                ref visitor,
                ref rootCtx,
                missingValueBahvior: TypeParserMissingValueBehavior.FallbackToDefaultValue
            );
        }

        if (context.TryGetPropertyValue(Property, out IValue? value))
        {
            if (_propertyReference.Breadcrumbs.IsRoot)
            {
                return value.VisitValueUnsafe(ref visitor, ref ctx);
            }

            // todo not implemented
        }

        return false;
    }

    /// <inheritdoc />
    public virtual bool Equals(IValue? other)
    {
        return other is LocalPropertyReferenceValue r && r._propertyReference.Equals(_propertyReference);
    }

    /// <inheritdoc />
    public bool Equals(IExpressionNode? other)
    {
        return other is LocalPropertyReferenceValue r && r._propertyReference.Equals(_propertyReference);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return obj is LocalPropertyReferenceValue r && Equals((IValue?)r);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return HashCode.Combine(2050227563, _propertyReference);
    }

    /// <inheritdoc />
    public override string ToString() => _propertyReference.ToString();

    bool IValue.VisitConcreteValueUnsafe<TVisitor>(ref TVisitor visitor) => false;
    bool IValue.IsNull => false;
    IPropertyReferenceValue IPropertyReferenceExpressionNode.Value => this;
}

/// <summary>
/// A strongly-typed reference to a property within the same file as the referencing property.
/// </summary>
/// <typeparam name="TReferencedValue">The type of value being referenced.</typeparam>
public class PropertyReferenceValue<TReferencedValue> : LocalPropertyReferenceValue, IPropertyReferenceValue<TReferencedValue>
    where TReferencedValue : IEquatable<TReferencedValue>
{
    /// <inheritdoc />
    public IType<TReferencedValue> Type { get; }

    public PropertyReferenceValue(in PropertyReference pref, DatProperty owner, DatProperty property, IType<TReferencedValue> type)
        : base(in pref, owner, property)
    {
        Type = type;
    }

    /// <inheritdoc />
    public bool TryEvaluateValue(out Optional<TReferencedValue> value, ref FileEvaluationContext ctx)
    {
        ValueVisitor visitor;
        visitor.Value = Optional<TReferencedValue>.Null;
        visitor.Success = false;

        VisitValueUnsafe(ref visitor, ref ctx);
        if (visitor.Success)
        {
            value = visitor.Value;
            return true;
        }

        value = Optional<TReferencedValue>.Null;
        return false;
    }

    /// <inheritdoc />
    public override bool Equals(IValue? other)
    {
        return other is PropertyReferenceValue<TReferencedValue> v && Type.Equals(v.Type) && base.Equals(other);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return HashCode.Combine(base.GetHashCode(), Type);
    }

    bool IValue<TReferencedValue>.TryGetConcreteValue(out Optional<TReferencedValue> value)
    {
        value = Optional<TReferencedValue>.Null;
        return false;
    }

    private struct ValueVisitor : IValueVisitor
    {
        public Optional<TReferencedValue> Value;
        public bool Success;

        /// <inheritdoc />
        public void Accept<TValue>(IType<TValue> type, Optional<TValue> value) where TValue : IEquatable<TValue>
        {
            if (typeof(TValue) == typeof(TReferencedValue))
            {
                Value = Unsafe.As<Optional<TValue>, Optional<TReferencedValue>>(ref value);
                Success = true;
                return;
            }

            ConvertVisitor<TReferencedValue> converter = default;
            converter.IsNull = !value.HasValue;

            converter.Accept(value.Value);
            if (!converter.WasSuccessful)
                return;

            Value = new Optional<TReferencedValue>(converter.Result);
            Success = true;
        }
    }
}