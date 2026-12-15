using System;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Properties;

namespace UnturnedDat.Data.Values;

/// <summary>
/// Keeps track of a stack of values keeping track of the current object type, a reference to it, etc. Also tracks lists.
/// </summary>
internal static class DatObjectStack
{
    private static ThreadLocal<Stack<ObjectStackContext>>? _stackLocal;

    [MemberNotNull(nameof(_stackLocal))]
    private static void EnsureLocalCreated()
    {
        if (_stackLocal != null)
            return;

        ThreadLocal<Stack<ObjectStackContext>> stackLocal = new ThreadLocal<Stack<ObjectStackContext>>();
        ThreadLocal<Stack<ObjectStackContext>>? old = Interlocked.CompareExchange(ref _stackLocal, stackLocal, null);
        if (old == null)
            return;

        stackLocal.Dispose();
    }

    /// <summary>
    /// Push a new context to this thread's object stack.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="context"/> is not <see cref="ObjectStackContext.Legacy"/> or <see cref="ObjectStackContext.Modern"/>.</exception>
    public static void Push(ObjectStackContext context)
    {
        if (context == null)
            throw new ArgumentNullException(nameof(context));

        EnsureLocalCreated();

        Stack<ObjectStackContext>? value = _stackLocal.Value;
        if (value == null)
        {
            value = new Stack<ObjectStackContext>(8);
            _stackLocal.Value = value;
        }

        if (value.Count > 0)
        {
            context.Parent = value.Peek();
        }
        value.Push(context);
    }

    /// <summary>
    /// Remove the latest context from this thread's object stack.
    /// </summary>
    /// <returns>Whether or not there was anything on the stack to pop.</returns>
    public static bool Pop()
    {
        EnsureLocalCreated();

        Stack<ObjectStackContext>? value = _stackLocal.Value;
        if (value == null || value.Count == 0)
        {
            return false;
        }

        ObjectStackContext val = value.Pop();
        if (val is IDisposable disp)
            disp.Dispose();
        return true;
    }

    /// <summary>
    /// Creates breadcrumbs that represents the current state of the stack.
    /// </summary>
    /// <exception cref="InvalidOperationException">The stack has contexts that don't have the required properties, or are not supported types.</exception>
    public static PropertyBreadcrumbs CreateBreadcrumbs()
    {
        EnsureLocalCreated();

        Stack<ObjectStackContext>? value = _stackLocal.Value;
        if (value == null || value.Count == 0)
        {
            return PropertyBreadcrumbs.Root;
        }

        PropertyBreadcrumbSection[] outArray;
        PropertyBreadcrumbSection[] array = ArrayPool<PropertyBreadcrumbSection>.Shared.Rent(value.Count);
        int count = 0;
        try
        {
            int previousListIndex = -1;
            foreach (ObjectStackContext context in value)
            {
                // build the array backwards
                int index = array.Length - count;

                LegacyExpansionFilter filter = context.Context.ToKeyFilter();

                switch (context)
                {
                    case ObjectStackObjectContext objectContext:
                        if (objectContext.Property == null)
                        {
                            throw new InvalidOperationException($"Object stack context encountered without a known property of type \"{objectContext.Type.TypeName.GetFullTypeName()}\".");
                        }

                        array[index] = new PropertyBreadcrumbSection(objectContext.Property, filter, previousListIndex);
                        ++count;
                        previousListIndex = -1;
                        break;

                    case ObjectStackListContext listContext:
                        if (previousListIndex != -1)
                        {
                            // add property-less index
                            array[index] = new PropertyBreadcrumbSection((string?)null!, filter, previousListIndex);
                            ++count;
                        }

                        previousListIndex = listContext.Index;
                        break;

                    case ObjectStackDictionaryContext dictContext:
                        array[index] = new PropertyBreadcrumbSection(dictContext.Key, filter, previousListIndex);
                        ++count;
                        previousListIndex = -1;
                        break;

                    default:
                        throw new InvalidOperationException($"Unknown stack context type encountered: {context.GetType().FullName}.");
                }

                ++count;
            }

            outArray = new PropertyBreadcrumbSection[count];
            int offset = array.Length - count;
            for (int i = 0; i < count; ++i)
            {
                outArray[i] = array[i + offset];
            }
        }
        finally
        {
            for (int i = array.Length - count; i < array.Length; ++i)
            {
                array[i] = default;
            }

            ArrayPool<PropertyBreadcrumbSection>.Shared.Return(array, false);
        }

        return new PropertyBreadcrumbs(outArray);
    }

    /// <summary>
    /// Get the top-most context on this thread's object stack.
    /// </summary>
    /// <returns>Whether or not there was anything on the stack to peek.</returns>
    public static bool TryGetCurrent([NotNullWhen(true)] out ObjectStackContext? currentContext)
    {
        EnsureLocalCreated();

        Stack<ObjectStackContext>? value = _stackLocal.Value;
        if (value == null || value.Count == 0)
        {
            currentContext = null;
            return false;
        }

        currentContext = value.Peek();
        return true;
    }
    
    internal static void Dispose()
    {
        Interlocked.Exchange(ref _stackLocal, null)?.Dispose();
    }

    /// <summary>
    /// Creates an enumerable that walks down the stack, starting at the current context and moving to the root-most context.
    /// </summary>
    public static DatObjectStackEnumerable AsEnumerable()
    {
        return DatObjectStackEnumerable.Instance;
    }

    public struct DatObjectStackEnumerable : IEnumerable<ObjectStackContext>
    {
        internal static readonly DatObjectStackEnumerable Instance = default;

        public DatObjectStackEnumerator GetEnumerator()
        {
            return new DatObjectStackEnumerator();
        }

        IEnumerator<ObjectStackContext> IEnumerable<ObjectStackContext>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public struct DatObjectStackEnumerator : IEnumerator<ObjectStackContext>
    {
        private readonly Stack<ObjectStackContext>? _stack;
        private Stack<ObjectStackContext>.Enumerator _enumerator;

        public int Count => _stack?.Count ?? 0;

#nullable disable

        /// <inheritdoc />
        public ObjectStackContext Current { get; private set; }

#nullable restore

        public DatObjectStackEnumerator()
        {
            EnsureLocalCreated();

            Stack<ObjectStackContext>? value = _stackLocal.Value;
            if (value == null || value.Count == 0)
            {
                return;
            }

            _stack = value;
            _enumerator = value.GetEnumerator();
        }

        /// <inheritdoc />
        public bool MoveNext()
        {
            if (_stack == null)
                return false;

            if (!_enumerator.MoveNext())
                return false;

            Current = _enumerator.Current;
            return true;
        }

        /// <inheritdoc />
        public void Reset()
        {
            if (_stack == null)
                return;

            _enumerator.Dispose();
            _enumerator = _stack.GetEnumerator();
        }

        // ReSharper disable once MemberHidesStaticFromOuterClass
        public void Dispose()
        {
            _enumerator.Dispose();
        }

        object? IEnumerator.Current => Current;
    }
}