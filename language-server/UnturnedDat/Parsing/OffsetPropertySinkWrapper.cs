using System;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Project.Semantics;

namespace UnturnedDat.Data.Parsing;

/// <summary>
/// A wrapper of <see cref="IReferencedPropertySink"/> that applies a fixed offset in characters to all referenced properties.
/// </summary>
internal sealed class OffsetPropertySinkWrapper : IReferencedPropertySink
{
    private readonly IReferencedPropertySink _sink;
    private readonly int _offset;

    /// <summary>
    /// Creates a <see cref="OffsetPropertySinkWrapper"/> or <see langword="null"/> if <paramref name="sink"/> is <see langword="null"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Negative offset.</exception>
    [return: NotNullIfNotNull(nameof(sink))]
    public static IReferencedPropertySink? Create(IReferencedPropertySink? sink, int offset)
    {
        switch (offset)
        {
            case 0:
                return sink;
            case < 0:
                throw new ArgumentOutOfRangeException(nameof(sink), offset, null);
        }

        switch (sink)
        {
            case null:
                return null;

            case OffsetPropertySinkWrapper otherWrapper:
                offset += otherWrapper._offset;
                sink = otherWrapper._sink;
                goto default;

            default:
                return new OffsetPropertySinkWrapper(sink, offset);
        }
    }

    private OffsetPropertySinkWrapper(IReferencedPropertySink sink, int offset)
    {
        _sink = sink;
        _offset = offset;
    }

    public void AcceptReferencedProperty(PropertyNodeSpan property)
    {
        if (property.PropertyNode == null || property.StartIndex != 0)
        {
            _sink.AcceptReferencedProperty(property);
            return;
        }

        string key = property.PropertyNode.Key;
        if (property.EndIndex < key.Length - 1)
        {
            _sink.AcceptReferencedProperty(property);
            return;
        }

        _sink.AcceptReferencedProperty(
            new PropertyNodeSpan(property.PropertyNode, property.StartIndex + _offset)
        );
    }

    public void AcceptDereferencedProperty(IPropertySourceNode property)
    {
        _sink.AcceptDereferencedProperty(property);
    }
}