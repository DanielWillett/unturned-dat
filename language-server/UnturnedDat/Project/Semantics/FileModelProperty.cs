using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Project.Semantics;

/// <summary>
/// A property in file, a modern or legacy object, or a dictionary.
/// </summary>
[DebuggerDisplay("{Property?.Key ?? PrimaryPropertyNode.ToString(),nq}: Included: {IsIncluded,nq}, Value: {Value}")]
public sealed class FileModelProperty
{
    internal object? Parent;

    /// <summary>
    /// Shadow properties are created for legacy objects that don't have a root property.
    /// <code>
    /// // Shadow Property: "Color"
    /// "Color_R" "255"
    /// "Color_G" "127"
    /// "Color_B" "16"
    /// </code>
    /// </summary>
    public bool IsShadowProperty => IsIncluded && PrimaryPropertyNode.PropertyNode == null;

    /// <summary>
    /// The root property node(s) for this property.
    /// </summary>
    /// <remarks>There will only be multiple nodes when single values span multiple properties, like legacy colors or vectors. Containers will be handled differently.</remarks>
    public required OneOrMore<PropertyNodeSpan> PropertyNodes { get; init; }

    /// <summary>
    /// The position of this property in it's file.
    /// </summary>
    public AssetDatPropertyPosition Position { get; init; }
    
    /// <summary>
    /// The primary root property node for this property.
    /// </summary>
    /// <remarks>This can be <see langword="default"/> for properties that don't contain a property with the actual key they're defined with, like legacy colors, vectors, objects, etc.</remarks>
    public required PropertyNodeSpan PrimaryPropertyNode { get; init; }

    /// <summary>
    /// The value of this property.
    /// </summary>
    public required FileModelValue Value
    {
        get;
        init
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));

            FileModelValue? oldValue = Interlocked.Exchange(ref field, value);
            if (oldValue != value && oldValue != null)
                Interlocked.CompareExchange(ref oldValue.Parent, null, this);

            value.Parent = this;
        }
    }

    /// <summary>
    /// The <see cref="DatProperty"/> corresponding to this value.
    /// </summary>
    public required DatProperty? Property { get; init; }
    
    /// <summary>
    /// Whether or not the property was included (not the value).
    /// </summary>
    public required bool IsIncluded { get; init; }

    public void AddAllPropertyNodesToSet(ICollection<IPropertySourceNode> nodes)
    {
        if (PrimaryPropertyNode.PropertyNode != null)
        {
            nodes.Add(PrimaryPropertyNode.PropertyNode);
        }
        foreach (PropertyNodeSpan node in PropertyNodes)
        {
            if (node.PropertyNode != null)
                nodes.Add(node.PropertyNode);
        }
    }

    /// <summary>
    /// If <paramref name="node"/> is referenced by this property, find the span associated with its reference.
    /// </summary>
    public bool TryFindSpan(IPropertySourceNode node, out PropertyNodeSpan span)
    {
        PropertyNodeSpan prim = PrimaryPropertyNode;
        if (node == prim.PropertyNode)
        {
            span = prim;
            return true;
        }

        foreach (PropertyNodeSpan s in PropertyNodes)
        {
            if (node != s.PropertyNode)
                continue;

            span = s;
            return true;
        }

        span = default;
        return false;
    }
}