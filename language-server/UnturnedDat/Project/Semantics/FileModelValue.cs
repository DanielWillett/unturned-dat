using System;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Project.Semantics;

/// <summary>
/// The base class for values in a file.
/// </summary>
[DebuggerDisplay("Included: {IsIncluded,nq}, Value: {Value}")]
public closed class FileModelValue
{
    internal object? Parent;

    /// <summary>
    /// Whether or not this value was directly read from the file, instead of (for example) read from a default value.
    /// </summary>
    public required bool IsIncluded { get; init; }
    
    /// <summary>
    /// The result of the parse operation that resulted in this value.
    /// </summary>
    public required TypeParserResult Result { get; set; }

    /// <summary>
    /// The real value of this property, possibly the default value.
    /// </summary>
    public required IValue? Value { get; init; }

    /// <summary>
    /// The file type this value is located in, if different than the property. Otherwise it should be <see cref="SpecPropertyContext.Unspecified"/>.
    /// </summary>
    public required SpecPropertyContext Location { get; init; }

    /// <summary>
    /// If there is a single node representing the value, the node of that value.
    /// </summary>
    public required IAnyValueSourceNode? ValueNode { get; init; }

    /// <summary>
    /// Gets the parent's source node, if possible.
    /// </summary>
    public IParentSourceNode? GetParentNode()
    {
        switch (Parent)
        {
            case FileModelListElement element:
                return (element.Parent as FileModelListValue)?.ValueNode as IParentSourceNode;

            case FileModelValue value:
                return value.ValueNode as IParentSourceNode;

            case FileModel model:
                return model.SourceFile;

            case FileModelProperty property:
                if (property.PrimaryPropertyNode.PropertyNode is { } node)
                    return node;

                foreach (PropertyNodeSpan span in property.PropertyNodes)
                {
                    if (span.PropertyNode != null)
                        return span.PropertyNode.Parent;
                }

                return null;

            default:
                return null;
        }
    }
}

/// <summary>
/// A value parsed from a traditional <see cref="ITypeParser{T}"/>.
/// </summary>
[DebuggerDisplay("Included: {IsIncluded,nq}, Value: {Value}, Type: {Type}")]
public class FileModelNonSemanticValue : FileModelValue
{
    /// <summary>
    /// The type of value.
    /// </summary>
    public required IType Type { get; init; }
}

/// <summary>
/// A value parsed as a <see cref="DatCustomType"/>
/// </summary>
[DebuggerDisplay("Included: {IsIncluded,nq}, Value: {Value}, Type: {Type}, Properties: {Properties.Length}")]
public sealed class FileModelObjectValue : FileModelValue, IFileModelWithProperties
{
    /// <inheritdoc cref="FileModelValue.Value"/>
    public DatObjectValue? ObjectValue => (DatObjectValue?)Value;

    /// <summary>
    /// The type of object this was parsed as.
    /// </summary>
    public required DatCustomType Type { get; init; }

    /// <summary>
    /// The context this object was parsed with.
    /// </summary>
    public required PropertyResolutionContext Context { get; init; }

    /// <summary>
    /// Array of properties indexed parallel to <see cref="DatObjectValue.Properties"/>.
    /// </summary>
    /// <remarks>Properties that failed to parse (not including values that fell back to a default value) will have a <see langword="null"/> value in their place.</remarks>
    public required ImmutableArray<FileModelProperty?> Properties
    {
        get;
        init
        {
            if (value.IsDefault)
            {
                value = ImmutableArray<FileModelProperty?>.Empty;
            }

            if (!field.IsDefault)
            {
                foreach (FileModelProperty? prop in field)
                {
                    if (prop != null)
                        Interlocked.CompareExchange(ref prop.Parent, null, this);
                }
            }

            field = value;

            if (value.IsDefault)
                return;

            foreach (FileModelProperty? prop in value)
            {
                if (prop != null)
                    prop.Parent = this;
            }
        }
    }
}

/// <summary>
/// A value parsed as a <see cref="IListType"/>
/// </summary>
[DebuggerDisplay("Included: {IsIncluded,nq}, Value: {Value}, Type: {Type}, Elements: {Elements.Length}")]
public sealed class FileModelListValue : FileModelValue
{
    /// <summary>
    /// The type of list this was parsed as.
    /// </summary>
    public required IListType Type { get; init; }

    /// <summary>
    /// The context this object was parsed with.
    /// </summary>
    public required PropertyResolutionContext Context { get; init; }

    /// <summary>
    /// Array of properties indexed parallel to <see cref="DatObjectValue.Properties"/>.
    /// </summary>
    public required ImmutableArray<FileModelListElement> Elements
    {
        get;
        init
        {
            if (value.IsDefault)
            {
                value = ImmutableArray<FileModelListElement>.Empty;
            }

            if (!field.IsDefault)
            {
                foreach (FileModelListElement e in field)
                {
                    Interlocked.CompareExchange(ref e.Parent, null, this);
                }
            }

            field = value;

            if (value.IsDefault)
                return;

            foreach (FileModelListElement e in value)
            {
                e.Parent = this;
            }
        }
    }

    /// <summary>
    /// For legacy lists, the property node of the count value.
    /// </summary>
    public IPropertySourceNode? CountProperty { get; init; }

    /// <summary>
    /// If this list value is a single value that was specified directly without using the list syntax.
    /// </summary>
    public bool IsSingleValue { get; init; }
}

/// <summary>
/// An element parsed from a <see cref="IListType"/>
/// </summary>
[DebuggerDisplay("[{Index,nq}] = {Value}")]
public sealed class FileModelListElement
{
    internal object? Parent;

    /// <summary>
    /// The index of this element.
    /// </summary>
    public required int Index { get; init; }

    /// <summary>
    /// The value of this element.
    /// </summary>
    [field: MaybeNull]
    public required FileModelValue Value
    {
        get;
        init
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));

            FileModelValue? oldValue = Interlocked.Exchange(ref field, value);
            if (oldValue != null && oldValue != value)
                Interlocked.CompareExchange(ref oldValue!.Parent, null, this);

            value.Parent = this;
        }
    }
}

/// <summary>
/// A value parsed as a <see cref="IDictionaryType"/>
/// </summary>
[DebuggerDisplay("Included: {IsIncluded,nq}, Value: {Value}, Type: {Type}, Properties: {Properties.Length}")]
public sealed class FileModelDictionaryValue : FileModelValue, IFileModelWithProperties
{
    /// <summary>
    /// The type of dictionary this was parsed as.
    /// </summary>
    public required IDictionaryType Type { get; init; }

    /// <inheritdoc/>
    public required PropertyResolutionContext Context { get; init; }

    /// <summary>
    /// Array of properties indexed parallel to <see cref="DatTypeWithProperties.AllPropertiesMap"/>.
    /// </summary>
    public required ImmutableArray<FileModelProperty> Properties
    {
#pragma warning disable CS8613 // Nullability of reference types in return type doesn't match implicitly implemented member.
        get;
#pragma warning restore CS8613
        init
        {
            if (value.IsDefault)
            {
                value = ImmutableArray<FileModelProperty>.Empty;
            }

            if (!field.IsDefault)
            {
                foreach (FileModelProperty prop in field)
                {
                    Interlocked.CompareExchange(ref prop.Parent, null, this);
                }
            }

            field = value;

            if (value.IsDefault)
                return;
            
            foreach (FileModelProperty prop in value)
            {
                prop.Parent = this;
            }
        }
    }
}

/// <summary>
/// Interface common to <see cref="FileModel"/>, <see cref="FileModelDictionaryValue"/>, and <see cref="FileModelObjectValue"/>.
/// </summary>
public interface IFileModelWithProperties
{
    /// <summary>
    /// The context this object was parsed with.
    /// </summary>
    PropertyResolutionContext Context { get; }

    /// <summary>
    /// Array of properties indexed parallel to <see cref="DatTypeWithProperties.AllPropertiesMap"/>.
    /// </summary>
    ImmutableArray<FileModelProperty?> Properties { get; }
}