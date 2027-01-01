using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Files;

namespace UnturnedDat.Data.Project.Semantics;

/// <summary>
/// Isolates a section of a property node's key.
/// </summary>
[DebuggerDisplay("{GetDebuggerDisplay(),nq}")]
public readonly struct PropertyNodeSpan : IEquatable<PropertyNodeSpan>
{
    /// <summary>
    /// The property node being referenced.
    /// </summary>
    public readonly IPropertySourceNode? PropertyNode;

    /// <summary>
    /// The first character's index in the property node's key. Inclusive.
    /// </summary>
    public readonly int StartIndex;

    /// <summary>
    /// The last character's index in the property node's key. Inclusive.
    /// </summary>
    /// <remarks>For an empty span, this may be <c><see cref="StartIndex"/> - 1</c>.</remarks>
    public readonly int EndIndex;

    /// <summary>
    /// The total number of characters in the span.
    /// </summary>
    public int Length
    {
        [DebuggerStepThrough]
        get => EndIndex - StartIndex + 1;
    }

    /// <summary>
    /// Gets a character within the span.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"/>
    public char this[int index]
    {
        [DebuggerStepThrough]
        get
        {
            string? k = PropertyNode?.Key;
            if (k == null)
                throw new ArgumentOutOfRangeException(nameof(index), index, null);

            int i = index + StartIndex;
            if (i < StartIndex || i > EndIndex || i >= k.Length)
                throw new ArgumentOutOfRangeException(nameof(index), index, null);

            return k[i];
        }
    }

    /// <summary>
    /// Whether or not this span is empty.
    /// </summary>
    public bool IsDefaultOrEmpty
    {
        [DebuggerStepThrough]
        get => PropertyNode == null || EndIndex <= StartIndex - 1;
    }

    /// <summary>
    /// Text selected from the property.
    /// </summary>
    public ReadOnlySpan<char> KeySpan
    {
        get
        {
            if (PropertyNode == null)
                return ReadOnlySpan<char>.Empty;

            string k = PropertyNode.Key;
            return k.AsSpan(StartIndex, Length);
        }
    }

    /// <summary>
    /// Creates a new <see cref="PropertyNodeSpan"/> within a node spanning two indices.
    /// </summary>
    /// <param name="propertyNode">The node to select a range from.</param>
    /// <param name="startIndex">The first character's index in the property node's key. Inclusive.</param>
    /// <param name="endIndex">The last character's index in the property node's key. Inclusive.</param>
    /// <exception cref="ArgumentNullException"/>
    /// <exception cref="ArgumentOutOfRangeException"/>
    /// <exception cref="ArgumentException"><paramref name="startIndex"/> and/or <paramref name="endIndex"/> are not fully contained within <paramref name="propertyNode"/>'s key size.</exception>
    [DebuggerStepThrough]
    public PropertyNodeSpan(IPropertySourceNode propertyNode, int startIndex, int endIndex)
    {
        if (propertyNode == null)
            throw new ArgumentNullException(nameof(propertyNode));

        if (startIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(startIndex), startIndex, null);

        if (endIndex < startIndex - 1)
            throw new ArgumentOutOfRangeException(nameof(endIndex), endIndex, null);

        string key = propertyNode.Key;
        if (startIndex == key.Length + 1)
            --startIndex;
        if (endIndex == key.Length + 1)
            --endIndex;
        if (startIndex >= key.Length)
            throw new ArgumentException(Properties.Resources.ArgumentException_PropertyNodeSpan_Contained, nameof(startIndex));
        if (endIndex >= key.Length)
            throw new ArgumentException(Properties.Resources.ArgumentException_PropertyNodeSpan_Contained, nameof(endIndex));
        
        PropertyNode = propertyNode;
        StartIndex = startIndex;
        EndIndex = endIndex;
    }

    /// <summary>
    /// Creates a new <see cref="PropertyNodeSpan"/> within a node starting at an index.
    /// </summary>
    /// <param name="propertyNode">The node to select a range from.</param>
    /// <param name="startIndex">The first character's index in the property node's key. Inclusive.</param>
    /// <exception cref="ArgumentNullException"/>
    /// <exception cref="ArgumentOutOfRangeException"/>
    /// <exception cref="ArgumentException"><paramref name="startIndex"/> is not in <paramref name="propertyNode"/>'s key size.</exception>
    [DebuggerStepThrough]
    public PropertyNodeSpan(IPropertySourceNode propertyNode, int startIndex)
    {
        if (propertyNode == null)
            throw new ArgumentNullException(nameof(propertyNode));

        if (startIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(startIndex), startIndex, null);

        string key = propertyNode.Key;
        if (startIndex > key.Length)
            throw new ArgumentException(Properties.Resources.ArgumentException_PropertyNodeSpan_Contained, nameof(startIndex));
        
        PropertyNode = propertyNode;
        StartIndex = startIndex;
        EndIndex = key.Length - 1;
    }

    /// <summary>
    /// Creates a new <see cref="PropertyNodeSpan"/> isolating the entire node's key.
    /// </summary>
    /// <param name="propertyNode">The node to fully select.</param>
    /// <exception cref="ArgumentNullException"/>
    [DebuggerStepThrough]
    public PropertyNodeSpan(IPropertySourceNode propertyNode)
    {
        PropertyNode = propertyNode ?? throw new ArgumentNullException(nameof(propertyNode));
        StartIndex = 0;
        EndIndex = propertyNode.Key.Length - 1;
    }

    /// <summary>
    /// Creates a <see cref="PropertyNodeSpan"/> from a node, or <see langword="default"/> if <paramref name="node"/> is <see langword="null"/>.
    /// </summary>
    public static PropertyNodeSpan FullOrDefault(IPropertySourceNode? node)
    {
        return node == null ? default : new PropertyNodeSpan(node);
    }

    /// <summary>
    /// Creates an empty <see cref="PropertyNodeSpan"/> that marks a position in the node
    /// </summary>
    public static PropertyNodeSpan Caret(IPropertySourceNode node, int position)
    {
        return new PropertyNodeSpan(node, position, position - 1);
    }

    /// <inheritdoc />
    public bool Equals(PropertyNodeSpan other)
    {
        return Equals(in other);
    }

    /// <summary>
    /// Determines whether or not this span contains another span.
    /// They must have the same <see cref="PropertyNode"/> for this to return <see langword="true"/>.
    /// </summary>
    public bool Contains(PropertyNodeSpan other)
    {
        return other.PropertyNode == PropertyNode && StartIndex <= other.StartIndex && EndIndex >= other.EndIndex;
    }

    /// <inheritdoc />
    public override bool Equals([NotNullWhen(true)] object? obj)
    {
        return obj is PropertyNodeSpan span && Equals(in span);
    }

    /// <inheritdoc cref="IEquatable{T}.Equals(T)" />
    public bool Equals(in PropertyNodeSpan span)
    {
        if (PropertyNode == null)
        {
            return span.PropertyNode == null;
        }

        if (span.PropertyNode == null)
            return false;

        return PropertyNode.Equals(span.PropertyNode) && StartIndex == span.StartIndex && EndIndex == span.EndIndex;
    }

    /// <summary>
    /// Compares a string value with the key span.
    /// </summary>
    public bool StringEquals(ReadOnlySpan<char> text, StringComparison comparison = StringComparison.Ordinal)
    {
        return KeySpan.Equals(text, comparison);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return HashCode.Combine(PropertyNode, ((StartIndex << 16) | (StartIndex >>> 16)) ^ EndIndex);
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    internal string GetDebuggerDisplay()
    {
        if (PropertyNode == null)
            return "<default>";

        string key = PropertyNode.Key;
        if (StartIndex == 0 && EndIndex == key.Length - 1)
            return $"[{key}]";

        if (StartIndex > key.Length)
            return $"{key}[]";

        int length = Math.Min(Length, key.Length - StartIndex);
        return StartIndex == 0
            ? $"[{key[..length]}]{key[length..]}"
            : $"{key[..StartIndex]}[{key.Substring(StartIndex, length)}]{key.Substring(StartIndex + length)}";
    }

    /// <inheritdoc />
    public override string ToString()
    {
        if (PropertyNode == null)
            return string.Empty;

        string key = PropertyNode.Key;
        return StartIndex > key.Length ? string.Empty : key.Substring(StartIndex, Math.Min(Length, key.Length - StartIndex));
    }

    /// <summary>
    /// Determines whether two <see cref="PropertyNodeSpan"/> values are equal.
    /// </summary>
    [DebuggerStepThrough]
    public static bool operator ==(PropertyNodeSpan left, PropertyNodeSpan right)
    {
        return left.Equals(in right);
    }

    /// <summary>
    /// Determines whether two <see cref="PropertyNodeSpan"/> values are different.
    /// </summary>
    [DebuggerStepThrough]
    public static bool operator !=(PropertyNodeSpan left, PropertyNodeSpan right)
    {
        return !left.Equals(in right);
    }
}