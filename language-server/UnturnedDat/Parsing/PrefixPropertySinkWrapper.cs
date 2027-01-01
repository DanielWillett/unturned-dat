using System;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Project.Semantics;

namespace UnturnedDat.Data.Parsing;

/// <summary>
/// A wrapper of <see cref="IReferencedPropertySink"/> that applies a fixed offset in characters to all referenced properties.
/// </summary>
internal sealed class PrefixPropertySinkWrapper : IReferencedPropertySink
{
    private readonly IReferencedPropertySink _sink;
    private readonly IReferencedPropertySink? _tee;
    private readonly int _offset;
    private readonly int _length;

    /// <summary>
    /// Creates a <see cref="PrefixPropertySinkWrapper"/> or <see langword="null"/> if <paramref name="sink"/> is <see langword="null"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Negative offset.</exception>
    [return: NotNullIfNotNull(nameof(sink))]
    public static IReferencedPropertySink? Create(IReferencedPropertySink? sink, int length, IReferencedPropertySink? tee = null)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length), length, null);

        int offset = 0;
        switch (sink)
        {
            case null:
                return tee != null ? Create(tee, length) : null;

            case PrefixPropertySinkWrapper otherWrapper:
                int startPos = otherWrapper._offset + otherWrapper._length;
                if (length >= startPos)
                {
                    // start where the other one ended
                    offset = startPos;
                    length -= startPos;
                }

                if (otherWrapper._tee == null)
                    sink = otherWrapper._sink;
                goto default;

            default:
                return new PrefixPropertySinkWrapper(sink, offset, length, tee);
        }
    }

    private PrefixPropertySinkWrapper(IReferencedPropertySink sink, int offset, int length, IReferencedPropertySink? tee)
    {
        _sink = sink;
        _offset = offset;
        _length = length;
        _tee = tee;
    }

    public void AcceptReferencedProperty(PropertyNodeSpan property)
    {
        IPropertySourceNode? node = property.PropertyNode;
        if (node == null)
            return;

        string k = node.Key;
        int endIndex = Math.Min(_offset + _length, k.Length) - 1;
        PropertyNodeSpan span = new PropertyNodeSpan(node, _offset, endIndex);
        if (_tee == null)
        {
            _sink.AcceptReferencedProperty(span);
        }
        else
        {
            _sink.AcceptReferencedProperty(property);
            _tee.AcceptReferencedProperty(span);
        }
    }

    public void AcceptDereferencedProperty(IPropertySourceNode property)
    {
        _sink.AcceptDereferencedProperty(property);
        _tee?.AcceptDereferencedProperty(property);
    }
}