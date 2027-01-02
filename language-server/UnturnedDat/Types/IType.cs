using System;
using System.Text.Json;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Types;

/// <summary>
/// Base interface for a parsable property type.
/// </summary>
public interface IType : IPropertyType, IEquatable<IType?>
{
    /// <summary>
    /// ID of the type which would be written in the Type field in JSON.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// Localized user-facing display name.
    /// </summary>
    string DisplayName { get; }

    /// <summary>
    /// Calls <see cref="ITypeVisitor.Accept"/> on the <paramref name="visitor"/> for this type if it's strongly typed.
    /// </summary>
    /// <remarks>Used to create a generic context for a <see cref="IType{T}"/> implementation.</remarks>
    void Visit<TVisitor>(ref TVisitor visitor)
        where TVisitor : ITypeVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    ;

    /// <summary>
    /// Writes all the information for this type instance to a JSON string or object.
    /// </summary>
    void WriteToJson(Utf8JsonWriter writer, JsonSerializerOptions options);
}

/// <summary>
/// A factory that can create types from JSON information.
/// </summary>
public interface ITypeFactory
{
    /// <summary>
    /// Resolves the type.
    /// </summary>
    /// <remarks>Some factories will just return themselves.</remarks>
    IType CreateType(in JsonElement typeDefinition, string typeId, IDatSpecificationReadContext spec, DatProperty owner, string context = "");
}

/// <summary>
/// A strongly-typed parsable property type.
/// </summary>
/// <typeparam name="TValue">The types of values that are parsed from this type.</typeparam>
public interface IType<TValue> : IType where TValue : IEquatable<TValue>
{
    /// <summary>
    /// The converter used to parse values for this type.
    /// </summary>
    ITypeParser<TValue> Parser { get; }

    /// <summary>
    /// Creates a dynamic value from a concrete value.
    /// </summary>
    IValue<TValue> CreateValue(Optional<TValue> value);
}

/// <summary>
/// A type with a list of elements.
/// </summary>
public interface IListType : IType
{
    /// <summary>
    /// The type used to parse list elements.
    /// </summary>
    IType ElementType { get; }
}

/// <summary>
/// A type with a list of key-value pairs.
/// </summary>
public interface IDictionaryType : IType
{
    /// <summary>
    /// The type used to parse keys. Usually just <see cref="StringType"/>.
    /// </summary>
    IType KeyType { get; }

    /// <summary>
    /// The type used to parse dictionary values.
    /// </summary>
    IType ValueType { get; }
}

/// <summary>
/// Allows a type to specify a set of other types that are referenced by this type.
/// </summary>
/// <remarks>For example, <see cref="ListType{TCountType,TElementType}"/> uses this to reference it's count and element types.</remarks>
public interface IReferencingType : IType
{
    /// <summary>
    /// Types that are referenced by this type.
    /// </summary>
    OneOrMore<IType> ReferencedTypes { get; }
}

/// <summary>
/// A type that references an asset reference.
/// </summary>
public interface IAssetReferenceType : IType
{
    /// <summary>
    /// List of available base asset types.
    /// </summary>
    OneOrMore<QualifiedType> BaseTypes { get; }

    bool SupportsThis { get; }
    bool PreventSelfReference { get; }
    bool CanDefineAsObject { get; }
    bool AcceptsIds { get; }
    bool AcceptsGuids { get; }
    bool AcceptsCategoryPrefix { get; }
}

/// <summary>
/// A type that provides <see cref="ValueMetadata{TValue}"/> for its values.
/// </summary>
/// <typeparam name="TValue">The types of values that are parsed from this type.</typeparam>
public interface IValueMetadataProviderType<TValue>
    where TValue : IEquatable<TValue>
{
    /// <summary>
    /// Attempt to populate a <see cref="ValueMetadata{TValue}"/> object for a value.
    /// </summary>
    /// <returns>Whether or not the metadata was populated.</returns>
    bool PopulateMetadata(IAnyValueSourceNode? node, ref FileEvaluationContext ctx, ValueMetadata<TValue> metadata, ValueMetadataIncludes includes);
}

/// <summary>
/// A type that provides auto-complete items.
/// </summary>
public interface IAutoCompleteProviderType : IType
{
    /// <summary>
    /// Object that provides auto-complete items for this type.
    /// </summary>
    IAutoCompleteProvider? AutoCompleteProvider { get; }
}

/// <summary>
/// A type that contains functionality to create source nodes out of a value.
/// </summary>
public interface ISourceWritableType<T> : IType<T>
    where T : IEquatable<T>
{
    /// <summary>
    /// Creates a value node for this type.
    /// </summary>
    /// <param name="value">The value to create a node for.</param>
    /// <param name="defaultNodeProperties">Placeholder value for the node properties passed into nodes.</param>
    /// <param name="format">Specifies how the returned node should be used.</param>
    IAnyValueSourceNode? CreateValueNode(T value, in AnySourceNodeProperties defaultNodeProperties, out SourceNodeWritableFormat format);
}

public interface ITypeVisitor
{
    /// <typeparam name="TValue">The types of values that are parsed from this type.</typeparam>
    void Accept<TValue>(IType<TValue> type) where TValue : IEquatable<TValue>;
}