using System;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Project.Semantics;

namespace UnturnedDat.Data.Parsing;

/// <summary>
/// Allows parsers to indicate that they are dependant on another property.
/// </summary>
public interface IReferencedPropertySink
{
    /// <summary>
    /// Indicates that this property and its entire hierarchy is being referenced by another explicitly defined property.
    /// For example, this is used to parse legacy color components by referencing their <c>Property_R</c>, <c>Property_G</c>, <c>Property_B</c> components.
    /// </summary>
    /// <remarks>
    /// This should only be called on properties that exist below or at the same level as the original property, not on properties within the original value's hierarchy.
    /// </remarks>
    /// <param name="property">The source node of the property being referenced, optionally including a span of the property specifically being referenced.</param>
    /// <exception cref="ArgumentNullException"/>
    void AcceptReferencedProperty(PropertyNodeSpan property);

    /// <summary>
    /// Indicates that this property is not being referenced and can be removed.
    /// <para>
    /// For example, this may happen for 'Color' in the following case, if 'Color' was a legacy-only color32 property
    /// <code>
    /// Color #ffffff
    /// Color_R 255
    /// Color_G 255
    /// Color_B 255
    /// </code>
    /// </para>
    /// </summary>
    /// <param name="property">The source node of the property being dereferenced.</param>
    /// <exception cref="ArgumentNullException"/>
    void AcceptDereferencedProperty(IPropertySourceNode property);
}

/// <summary>
/// Extensions for implementations of <see cref="IReferencedPropertySink"/>.
/// </summary>
public static class ReferencedPropertySinkExtensions
{
    /// <summary>
    /// Creates a new <see cref="IReferencedPropertySink"/> that applies a character offset to any calls to <see cref="IReferencedPropertySink.AcceptReferencedProperty"/>.
    /// </summary>
    /// <remarks>This effect will only be applied to spans that stretch the entire property.</remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="offset"/> is negative.</exception>
    [return: NotNullIfNotNull(nameof(sink))]
    public static IReferencedPropertySink? ApplyOffset(this IReferencedPropertySink? sink, int offset)
    {
        return OffsetPropertySinkWrapper.Create(sink, offset);
    }
}