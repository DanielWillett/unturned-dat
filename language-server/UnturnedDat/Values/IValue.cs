using System;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
#pragma warning disable CS8500 // This takes the address of, gets the size of, or declares a pointer to a managed type

namespace UnturnedDat.Data.Values;

/// <summary>
/// A dynamic value that can be resolved at runtime.
/// </summary>
public interface IValue : IEquatable<IValue?>
{
    /// <summary>
    /// Whether or not this value represents a <see langword="null"/> value.
    /// </summary>
    /// <remarks>It's still possible for a value to evaluate to <see langword="null"/> even if this is <see langword="false"/>.</remarks>
    bool IsNull { get; }

    /// <summary>
    /// Attempts to reduce this value into a value that can be accessed using <see cref="VisitConcreteValueUnsafe{TVisitor}"/>.
    /// </summary>
    /// <param name="ctx">File context.</param>
    /// <param name="value">The new value, or <see langword="this"/> if this value is already able to be accessed concretely.</param>
    /// <returns><see langword="true"/> if the value could be reduced, otherwise <see langword="false"/>.</returns>
    bool TryCreateConcreteValue(ref FileEvaluationContext ctx, [NotNullWhen(true)] out IValue? value);

    /// <summary>
    /// Writes this value to a <see cref="Utf8JsonWriter"/> in a way that it can be recreated later.
    /// </summary>
    void WriteToJson(Utf8JsonWriter writer, JsonSerializerOptions options);

    /// <summary>
    /// Attempts to invoke <see cref="IValueVisitor.Accept"/> on the current value, but only when the value can be determined without context.
    /// </summary>
    /// <remarks>Unsafe because <paramref name="visitor"/> must be a fixed variable, such as a local variable.</remarks>
    bool VisitConcreteValueUnsafe<TVisitor>(ref TVisitor visitor)
        where TVisitor : IValueVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    ;

    /// <summary>
    /// Attempts to invoke <see cref="IValueVisitor.Accept"/> on the current value, evaluating with context if necessary.
    /// </summary>
    /// <remarks>Unsafe because <paramref name="visitor"/> must be a fixed variable, such as a local variable.</remarks>
    bool VisitValueUnsafe<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
        where TVisitor : IValueVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    ;
}

/// <summary>
/// A strongly-typed dynamic value that can be resolved at runtime.
/// </summary>
public interface IValue<TValue> : IValue where TValue : IEquatable<TValue>
{
    /// <summary>
    /// The type stored in this value.
    /// </summary>
    IType<TValue> Type { get; }

    /// <summary>
    /// Attempts to evaluate the value without any workspace context.
    /// </summary>
    bool TryGetConcreteValue(out Optional<TValue> value);

    /// <summary>
    /// Attempts to evaluate the current value of this <see cref="IValue{TValue}"/>.
    /// </summary>
    bool TryEvaluateValue(out Optional<TValue> value, ref FileEvaluationContext ctx);
}

/// <summary>
/// Used by <see cref="IValue.VisitConcreteValueUnsafe{TVisitor}"/> and <see cref="IValue.VisitValueUnsafe{TVisitor}"/> to enter a strongly typed context.
/// </summary>
public interface IValueVisitor
{
    /// <summary>
    /// Invoked by <see cref="IValue.VisitConcreteValueUnsafe{TVisitor}"/> and <see cref="IValue.VisitValueUnsafe{TVisitor}"/>.
    /// </summary>
    void Accept<TValue>(IType<TValue> type, Optional<TValue> value) where TValue : IEquatable<TValue>;
}

/// <summary>
/// Extension methods for <see cref="IValue"/> and <see cref="IValue{TValue}"/>
/// </summary>
public static class ValueExtensions
{
    extension(IValue? value)
    {
        /// <summary>
        /// Determines whether or not a value is inconclusive, meaning it's value was unable to be reliably calculated for some reason.
        /// </summary>
        public bool IsInconclusive => value is IInconclusiveValue;

        /// <summary>
        /// Attempts to invoke <see cref="IGenericVisitor.Accept"/> on the current value without context.
        /// </summary>
        /// <remarks>If the value is <see langword="null"/>, the visitor will be invoked using a <see langword="null"/> <see cref="string"/> value.</remarks>
        /// <param name="visitor">Visitor which will accept the result.</param>
        /// <returns><see langword="false"/> if the visitor didn't get invoked, otherwise <see langword="true"/>.</returns>
        public bool VisitConcreteValueGeneric<TVisitor>(ref TVisitor visitor)
            where TVisitor : IGenericVisitor
#if __USE_REF_STRUCTS
            , allows ref struct
#endif
        {
            TVisitor fVisitor = visitor;
            bool r = value.VisitConcreteValueGenericUnsafe(ref fVisitor);
            visitor = fVisitor;
            return r;
        }

        /// <remarks>Unsafe because <paramref name="visitor"/> must be a fixed variable, such as a local variable.</remarks>
        /// <inheritdoc cref="ValueExtensions.VisitConcreteValueGeneric{TVisitor}"/>
        public unsafe bool VisitConcreteValueGenericUnsafe<TVisitor>(ref TVisitor visitor)
            where TVisitor : IGenericVisitor
#if __USE_REF_STRUCTS
            , allows ref struct
#endif
        {
            if (value == null)
            {
                return false;
            }

            ValueVisitor<TVisitor> v;
            v.Visited = false;
            fixed (TVisitor* visitorPtr = &visitor)
            {
                v.Visitor = visitorPtr;
                v.Visited &= value.VisitConcreteValueUnsafe(ref v);
            }

            return v.Visited;
        }

        /// <summary>
        /// Attempts to invoke <see cref="IGenericVisitor.Accept"/> on the current value, evaluating with context.
        /// </summary>
        /// <remarks>If the value is <see langword="null"/>, the visitor will be invoked using a <see langword="null"/> <see cref="string"/> value.</remarks>
        /// <param name="visitor">Visitor which will accept the result.</param>
        /// <param name="ctx">Workspace context.</param>
        /// <returns><see langword="false"/> if the visitor didn't get invoked, otherwise <see langword="true"/>.</returns>
        public bool VisitValueGeneric<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
            where TVisitor : IGenericVisitor
#if __USE_REF_STRUCTS
            , allows ref struct
#endif
        {
            TVisitor fVisitor = visitor;
            bool r = value.VisitValueGenericUnsafe(ref fVisitor, ref ctx);
            visitor = fVisitor;
            return r;
        }

        /// <remarks>Unsafe because <paramref name="visitor"/> must be a fixed variable, such as a local variable.</remarks>
        /// <inheritdoc cref="ValueExtensions.VisitValueGeneric{TVisitor}"/>
        public unsafe bool VisitValueGenericUnsafe<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
            where TVisitor : IGenericVisitor
#if __USE_REF_STRUCTS
            , allows ref struct
#endif
        {
            if (value == null)
            {
                return false;
            }

            ValueVisitor<TVisitor> v;
            v.Visited = false;
            fixed (TVisitor* visitorPtr = &visitor)
            {
                v.Visitor = visitorPtr;
                v.Visited &= value.VisitValueUnsafe(ref v, ref ctx);
            }

            return v.Visited;
        }

        /// <summary>
        /// Attempts to get the value of the current value without context and convert the result to <typeparamref name="TResult"/> if necessary.
        /// </summary>
        /// <typeparam name="TResult">The destination type.</typeparam>
        /// <param name="result">Converted value.</param>
        /// <returns>Whether or not the value could be determined without context and converted.</returns>
        public bool TryGetConcreteValueAs<TResult>(out Optional<TResult> result) where TResult : IEquatable<TResult>
        {
            ValueConvertVisitor<TResult> v = default;

            if (value == null || !value.VisitConcreteValueUnsafe(ref v))
            {
                result = Optional<TResult>.Null;
                return false;
            }

            result = v.Result;
            return v.Visited;
        }

        /// <summary>
        /// Attempts to get the value of the current value and convert the result to <typeparamref name="TResult"/> if necessary, evaluating with context.
        /// </summary>
        /// <typeparam name="TResult">The destination type.</typeparam>
        /// <param name="ctx">Workspace context.</param>
        /// <param name="result">Converted value.</param>
        /// <returns>Whether or not the value could be determined and converted.</returns>
        public bool TryGetValueAs<TResult>(ref FileEvaluationContext ctx, out Optional<TResult> result)
            where TResult : IEquatable<TResult>
        {
            ValueConvertVisitor<TResult> v = default;

            if (value == null || !value.VisitValueUnsafe(ref v, ref ctx))
            {
                result = Optional<TResult>.Null;
                return false;
            }

            result = v.Result;
            return v.Visited;
        }

        /// <inheritdoc cref="ValueExtensions.TryGetValueAs{TResult}(IValue?,ref FileEvaluationContext,out Optional{TResult})"/>
        public bool TryGetValueAs<TResult>(ref FileEvaluationContext ctx, out TResult? result)
            where TResult : class, IEquatable<TResult>
        {
            if (!value.TryGetValueAs(ref ctx, out Optional<TResult> r))
            {
                result = null;
                return false;
            }

            result = r.HasValue ? r.Value : null;
            return true;
        }

        /// <summary>
        /// Attempts to get the value of the current value without context and convert the result to <typeparamref name="TResult"/> if necessary, returning <paramref name="defaultValue"/> if this process fails.
        /// </summary>
        /// <typeparam name="TResult">The destination type.</typeparam>
        /// <param name="defaultValue">The value to return if the <see cref="IValue"/> couldn't be fetched.</param>
        /// <returns>The converted value, or <paramref name="defaultValue"/> if getting or conversion fails.</returns>
        public Optional<TResult> GetConcreteValueOrDefault<TResult>(Optional<TResult> defaultValue) where TResult : IEquatable<TResult>
        {
            if (value == null || !value.TryGetConcreteValueAs(out Optional<TResult> optional))
            {
                return defaultValue;
            }

            return optional;
        }

        /// <summary>
        /// Attempts to get the value of the current value without context and convert the result to <typeparamref name="TResult"/> if necessary, evaluating with context, returning <paramref name="defaultValue"/> if this process fails.
        /// </summary>
        /// <typeparam name="TResult">The destination type.</typeparam>
        /// <param name="ctx">Workspace context.</param>
        /// <param name="defaultValue">The value to return if the <see cref="IValue"/> couldn't be fetched.</param>
        /// <returns>The converted value, or <paramref name="defaultValue"/> if getting or conversion fails.</returns>
        public Optional<TResult> GetValueOrDefault<TResult>(ref FileEvaluationContext ctx, Optional<TResult> defaultValue) where TResult : IEquatable<TResult>
        {
            if (value == null || !value.TryGetValueAs(ref ctx, out Optional<TResult> optional))
            {
                return defaultValue;
            }

            return optional;
        }

        /// <summary>
        /// Gets the <see cref="IType"/> representing a value, or <see langword="null"/> if it doesn't have one.
        /// </summary>
        /// <remarks>Only works on concrete values.</remarks>
        public IType? GetValueType()
        {
            if (value == null)
                return null;

            TypeVisitor v;
            v.Type = null;
            value.VisitConcreteValueUnsafe(ref v);

            if (v.Type == null)
            {
                if (value is IPropertyReferenceValue propRef)
                {
                    propRef.Property.Type.TryGetConcreteType(out v.Type);
                }
            }

            return v.Type;
        }

        /// <summary>
        /// Attempts to invoke <see cref="IValueVisitor.Accept"/> on the current value, but only when the value can be determined without context.
        /// </summary>
        public bool VisitConcreteValue<TVisitor>(ref TVisitor visitor)
            where TVisitor : IValueVisitor
#if __USE_REF_STRUCTS
            , allows ref struct
#endif
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));

            TVisitor fVisitor = visitor;
            bool r = value.VisitConcreteValueUnsafe(ref visitor);
            visitor = fVisitor;
            return r;
        }

        /// <summary>
        /// Attempts to invoke <see cref="IValueVisitor.Accept"/> on the current value, evaluating with context if necessary.
        /// </summary>
        public bool VisitValue<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
            where TVisitor : IValueVisitor
#if __USE_REF_STRUCTS
            , allows ref struct
#endif
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));

            TVisitor fVisitor = visitor;
            bool r = value.VisitValueUnsafe(ref visitor, ref ctx);
            visitor = fVisitor;
            return r;
        }
    }

    private struct TypeVisitor : IValueVisitor
    {
        public IType? Type;
        public void Accept<TValue>(IType<TValue> type, Optional<TValue> value) where TValue : IEquatable<TValue>
        {
            Type = type;
        }
    }

    private unsafe struct ValueVisitor<TVisitor> : IValueVisitor
        where TVisitor : IGenericVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        public TVisitor* Visitor;
        public bool Visited;

        public void Accept<T>(IType<T> type, Optional<T> value) where T : IEquatable<T>
        {
            if (value.HasValue)
            {
                Visitor->Accept(value.Value);
            }
            else if (default(T) == null)
            {
                Visitor->Accept(default(T));
            }
            else
            {
                Visitor->Accept<string>(null);
            }

            Visited = true;
        }
    }

    private struct ValueConvertVisitor<TResult> : IValueVisitor where TResult : IEquatable<TResult>
    {
        public bool Visited;
        public Optional<TResult> Result;

        public void Accept<TValue>(IType<TValue> type, Optional<TValue> value) where TValue : IEquatable<TValue>
        {
            if (!value.HasValue)
            {
                Result = Optional<TResult>.Null;
                Visited = true;
                return;
            }

            Visited = ConvertVisitor<TResult>.TryConvert(value.Value, out Result);
        }
    }
}