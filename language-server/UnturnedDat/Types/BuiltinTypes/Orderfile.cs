using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Types;

/// <summary>
/// An Orderfile defines the ideal order of properties in asset files.
/// </summary>
[SpecificationType(FactoryMethod = nameof(Create))]
#if NET5_0_OR_GREATER
[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.NonPublicMethods)]
#endif
public sealed class Orderfile : DatFileType
{
    /// <summary>
    /// Link to the documentation for Orderfiles.
    /// </summary>
    internal const string? OrderfileDocs = null; // TODO

    public const string TypeId = "UnturnedDat.Data.Types.Orderfile, DanielWillett.UnturnedDat";

    internal Orderfile(IAssetSpecDatabase database)
        : base(new QualifiedType(TypeId, isCaseInsensitive: true), null, default)
    {
        DisplayNameIntl = Resources.Type_Name_Orderfile;
        Docs = OrderfileDocs;
        IsProjectFile = true;

        if (database.IsInitialized)
        {
            GenerateProperties(database);
        }
        else
        {
            database.OnInitialize(services => GenerateProperties(services.Database));
        }
    }

    /// <summary>
    /// Factory method for the <see cref="Orderfile"/> type.
    /// </summary>
    private static Orderfile Create(in SpecificationTypeFactoryArgs args)
    {
        return FromDatabase(args.Context.Database);
    }

    /// <summary>
    /// Automatically generates an orderfile type for a given database.
    /// </summary>
    /// <remarks>If the database hasn't been initialized yet the properties of the returned object may not be filled out yet.</remarks>
    public static Orderfile FromDatabase(IAssetSpecDatabase database)
    {
        return new Orderfile(database);
    }

    // set up auto-generated auto-complete for the Orderfile file type
    private Task GenerateProperties(IAssetSpecDatabase database)
    {
        ImmutableArray<DatProperty>.Builder properties = ImmutableArray.CreateBuilder<DatProperty>(database.FileTypes.Count);
        int firstCustomTypeIndex = 0;

        // skip this type if it's in there for some reason
        HashSet<QualifiedType> processed = [ TypeName ];

        foreach (DatFileType type in database.FileTypes.Values.OrderByDescending(x => x is not DatAssetFileType))
        {
            AddDatFileType(database, type, properties, processed, ref firstCustomTypeIndex);
        }

        foreach (DatType type in database.AllTypes.Values)
        {
            AddDatFileType(database, type, properties, processed, ref firstCustomTypeIndex);
        }

        Properties = properties.MoveToImmutableOrCopy();
        return Task.CompletedTask;
    }

    private void AddDatFileType(IAssetSpecDatabase database, DatType type, ImmutableArray<DatProperty>.Builder properties, HashSet<QualifiedType> processed, ref int firstCustomTypeIndex)
    {
        QualifiedType typeName = type.TypeName;

        if (!processed.Add(typeName))
            return;

        if (type.BaseType != null)
        {
            AddDatFileType(database, type.BaseType, properties, processed, ref firstCustomTypeIndex);
        }

        bool isFile = type is DatFileType;

        if (TypeHasLocalizationProperties(type))
        {
            OrderfileListElementType elementType = new OrderfileListElementType(database, type, true);
            string key = PropertyReference.CreateContextSpecifier(SpecPropertyContext.Localization) + typeName.Type;
            DatProperty property = DatProperty.Create(key, ListType.Create(elementType), this, default, SpecPropertyContext.Property);
            if (isFile)
            {
                properties.Insert(firstCustomTypeIndex, property);
                ++firstCustomTypeIndex;
            }
            else
            {
                properties.Add(property);
            }

            if (type is IDatTypeWithLocalizationProperties lcl)
            {
                foreach (DatProperty existingProperty in lcl.LocalizationProperties)
                {
                    AddReferencedType(database, existingProperty.Type, properties, processed, ref firstCustomTypeIndex);
                }
            }
        }

        if (type is DatTypeWithProperties propertyType)
        {
            OrderfileListElementType elementType = new OrderfileListElementType(database, propertyType, false);
            string key = typeName.Type;
            DatProperty property = DatProperty.Create(key, ListType.Create(elementType), this, default, SpecPropertyContext.Property);
            if (isFile)
            {
                properties.Insert(firstCustomTypeIndex, property);
                ++firstCustomTypeIndex;
            }
            else
            {
                properties.Add(property);
            }

            foreach (DatProperty existingProperty in propertyType.Properties)
            {
                AddReferencedType(database, existingProperty.Type, properties, processed, ref firstCustomTypeIndex);
            }
        }
    }

    private void AddReferencedType(IAssetSpecDatabase database, IPropertyType type, ImmutableArray<DatProperty>.Builder properties, HashSet<QualifiedType> processed, ref int firstCustomTypeIndex)
    {
        if (type is DatType dt)
        {
            AddDatFileType(database, dt, properties, processed, ref firstCustomTypeIndex);
        }
        else if (type is IReferencingType refType)
        {
            OneOrMore<IType> referencedTypes = refType.ReferencedTypes;
            foreach (IType referencedType in referencedTypes)
            {
                AddReferencedType(database, referencedType, properties, processed, ref firstCustomTypeIndex);
            }
        }
    }

    private static bool TypeHasLocalizationProperties(DatType type)
    {
        if (type is IDatTypeWithLocalizationProperties { LocalizationProperties.IsDefaultOrEmpty: false })
            return true;

        if (type is not DatTypeWithProperties propertyType)
            return false;

        foreach (DatProperty property in propertyType.Properties)
        {
            if (property.Type is DatType dt && TypeHasLocalizationProperties(dt))
            {
                return true;
            }

            if (property.Type.TrimmingBehavior >= PropertySearchTrimmingBehavior.CreatesOtherPropertiesInLinkedFiles)
            {
                return true;
            }

            if (property.Type is IReferencingType refType && refType.ReferencedTypes.Any(x => x is DatType dt && TypeHasLocalizationProperties(dt)))
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed class OrderfileListElementType :
    BaseType<string, OrderfileListElementType>,
    ITypeParser<string>,
    IAutoCompleteProviderType,
    IValueAutoCompleteProvider
{
    private readonly IAssetSpecDatabase _database;
    private readonly DatType _type;
    private readonly bool _isLocalization;

    /// <inheritdoc />
    public override string Id => "UnturnedDat.Data.Types.OrderfileListElementType, DanielWillett.UnturnedDat";

    /// <inheritdoc />
    public override string DisplayName => Resources.Type_Name_OrderfilePropertyReference;

    /// <inheritdoc />
    public override ITypeParser<string> Parser => this;

    internal OrderfileListElementType(IAssetSpecDatabase database, DatType type, bool isLocalization)
    {
        _database = database;
        _type = type ?? throw new ArgumentNullException(nameof(type));
        _isLocalization = isLocalization;
    }

    /// <inheritdoc />
    public override void WriteToJson(Utf8JsonWriter writer, JsonSerializerOptions options) { WriteTypeName(writer); }

    /// <inheritdoc />
    protected override bool Equals(OrderfileListElementType other)
    {
        return other._type.Equals(_type) && other._isLocalization == _isLocalization;
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return HashCode.Combine(422463129, _type.TypeName, _isLocalization);
    }

    /// <inheritdoc />
    public bool TryParse(ref TypeParserArgs<string> args, ref FileEvaluationContext ctx, out Optional<string> value)
    {
        if (TypeParsers.TryApplyMissingValueBehavior(ref args, ref ctx, out value, out bool rtn))
        {
            return rtn;
        }

        if (!TypeParsers.String.TryParse(ref args, ref ctx, out value))
        {
            return false;
        }

        if (args.DiagnosticSink == null)
        {
            return true;
        }

        IValueSourceNode valueNode = (IValueSourceNode)args.ValueNode!;
        string strValue = valueNode.Value;
        if (strValue is [ '_' ])
        {
            return true;
        }

        DatProperty? property = null;
        if (strValue.Length > 0 && strValue[0] == '@')
        {
            ReadOnlySpan<char> propRefIntl;
            if (strValue.Length > 1 && strValue[1] == '(' && strValue[^1] == ')')
                propRefIntl = strValue.AsSpan(2, strValue.Length - 3);
            else
                propRefIntl = strValue.AsSpan(1);

            strValue = StringHelper.Unescape(propRefIntl);
            PropertyReference pRef = PropertyReference.Parse(strValue);
            for (DatTypeWithProperties? baseType = _type.BaseType; baseType != null && property == null; baseType = baseType.BaseType)
            {
                property = FindProperty(
                    baseType,
                    in pRef
                );
            }
        }
        else if (strValue.Length > 0 && strValue[0] == '$')
        {
            ReadOnlySpan<char> typeNameIntl;
            if (strValue.Length > 1 && strValue[1] == '(' && strValue[^1] == ')')
                typeNameIntl = strValue.AsSpan(2, strValue.Length - 3);
            else
                typeNameIntl = strValue.AsSpan(1);

            strValue = StringHelper.Unescape(typeNameIntl);
            QualifiedType type = new QualifiedType(strValue, isCaseInsensitive: true);
            if (!_database.TryFindType(type, out DatType? dt, _type))
            {
                args.DiagnosticSink?.UPROJ2002(ref args, strValue);
            }
            else if (!type.IsNormalized || !string.Equals(type.Type, dt.TypeName.Type, StringComparison.Ordinal))
            {
                args.DiagnosticSink?.UPROJ1002(ref args, strValue, dt.TypeName.Type);
            }

            return true;
        }
        else
        {
            strValue = StringHelper.Unescape(strValue);
            PropertyReference propRef = new PropertyReference(SpecPropertyContext.Unspecified, null, strValue);
            property = FindProperty(_type, in propRef);
        }

        if (property == null)
        {
            args.DiagnosticSink?.UPROJ2001(ref args, strValue);
        }
        else if (!string.Equals(strValue, property.Key, StringComparison.Ordinal))
        {
            args.DiagnosticSink?.UPROJ1001(ref args, strValue, property.Key);
        }

        return true;
    }

    private DatProperty? FindProperty(DatType type, in PropertyReference propRef)
    {
        ImmutableArray<DatProperty> properties;
        ImmutableArray<DatProperty>.Builder? fallback;
        if (_isLocalization)
        {
            if (type is IDatTypeWithLocalizationProperties lcl)
            {
                properties = lcl.LocalizationProperties;
                fallback = lcl.LocalizationPropertiesBuilder;
            }
            else
            {
                properties = ImmutableArray<DatProperty>.Empty;
                fallback = null;
            }
        }
        else
        {
            if (type is DatTypeWithProperties props)
            {
                properties = props.Properties;
                fallback = props.PropertiesBuilder;
            }
            else
            {
                properties = ImmutableArray<DatProperty>.Empty;
                fallback = null;
            }
        }
        
        DatProperty? p = FindProperty(type, properties, fallback, in propRef, isAlt: false);
        if (p != null)
            return p;

        if (_isLocalization)
        {
            if (type is DatTypeWithProperties props)
            {
                properties = props.Properties;
                fallback = props.PropertiesBuilder;
            }
            else
            {
                properties = ImmutableArray<DatProperty>.Empty;
                fallback = null;
            }
        }
        else
        {
            if (type is IDatTypeWithLocalizationProperties lcl)
            {
                properties = lcl.LocalizationProperties;
                fallback = lcl.LocalizationPropertiesBuilder;
            }
            else
            {
                properties = ImmutableArray<DatProperty>.Empty;
                fallback = null;
            }
        }

        return FindProperty(type, properties, fallback, in propRef, isAlt: true);
    }

    private static DatProperty? FindProperty(
        DatType type, ImmutableArray<DatProperty> properties, ImmutableArray<DatProperty>.Builder? fallbackProperties, in PropertyReference propertyReference, bool isAlt
    )
    {
        if (propertyReference.TypeName != null && !type.TypeName.Equals(propertyReference.TypeName))
        {
            return null;
        }

        string propName = propertyReference.PropertyName;
        foreach (DatProperty property in properties)
        {
            if (isAlt && property.Type.TrimmingBehavior < PropertySearchTrimmingBehavior.CreatesOtherPropertiesInLinkedFiles)
                continue;

            if (property.Key.Equals(propName, StringComparison.OrdinalIgnoreCase))
                return property;
        }

        if (fallbackProperties != null)
        {
            foreach (DatProperty property in fallbackProperties)
            {
                if (isAlt && property.Type.TrimmingBehavior < PropertySearchTrimmingBehavior.CreatesOtherPropertiesInLinkedFiles)
                    continue;

                if (property.Key.Equals(propName, StringComparison.OrdinalIgnoreCase))
                    return property;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public bool TryReadValueFromJson<TDataRefReadContext>(in JsonElement json,
        out Optional<string> value,
        IType<string> valueType,
        IDatSpecificationReadContext readContext,
        ref TDataRefReadContext dataRefContext) where TDataRefReadContext : IDataRefReadContext?
    {
        return TypeParsers.String.TryReadValueFromJson(in json, out value, valueType, readContext, ref dataRefContext);
    }

    /// <inheritdoc />
    public void WriteValueToJson(Utf8JsonWriter writer, string value, IType<string> valueType, JsonSerializerOptions options)
    {
        TypeParsers.String.WriteValueToJson(writer, value, valueType, options);
    }

    IAutoCompleteProvider IAutoCompleteProviderType.AutoCompleteProvider => this;

    void IValueAutoCompleteProvider.GetValueAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        ISourceNode? valueNode,
        IParentSourceNode parentNode,
        int insertIndex,
        in AutoCompleteContext keyContext)
    {
        if (parentNode is not IListSourceNode listNode)
            return;

        if (parentNode.Parent is not IPropertySourceNode { Key: { Length: > 0 } key } propNode || propNode.Parent != propNode.File)
            return;

        ReadOnlySpan<char> propName = PropertyReference.TryRemoveContext(key, out SpecPropertyContext propContext);
        if (propContext is not SpecPropertyContext.Unspecified and not SpecPropertyContext.Property and not SpecPropertyContext.Localization)
        {
            return;
        }

        if (propContext == SpecPropertyContext.Unspecified)
            propContext = SpecPropertyContext.Property;

        if (!ctx.Services.Database.TryFindType(new QualifiedType(propName, true), out DatType? type))
        {
            return;
        }

        ImmutableArray<ISourceNode> children = listNode.Children;

        ISourceNode? nextNode = insertIndex >= children.Length ? null : children[insertIndex];
        ISourceNode? prevNode;
        if (children.IsEmpty)
            prevNode = null;
        else if (nextNode == null)
            prevNode = children[^1];
        else if (nextNode.ChildIndex > 0)
            prevNode = children[nextNode.ChildIndex - 1];
        else
            prevNode = null;

        if (prevNode is not IValueSourceNode { Value: "_" } && nextNode is not IValueSourceNode { Value: "_" })
        {
            results.Add(new AutoCompleteResult("_", AutoCompleteResultType.Value, valueNode, in keyContext)
            {
                Flags = AutoCompleteFlags.Keyword,
                InlineDescription = Resources.AutoComplete_Desc_Orderfile_Underscore_Inline,
                Description = Resources.AutoComplete_Desc_Orderfile_Underscore,
                ValueType = this,
                SortingKey = "00000"
            });
        }

        bool sectionHasAnchor = false;

        int prevNodeMetaIndex = prevNode?.ChildIndex ?? -1;
        int nextNodeMetaIndex = nextNode?.ChildIndex ?? -1;

        if (prevNodeMetaIndex != -1 && prevNodeMetaIndex < children.Length)
        {
            loop: for (int i = prevNodeMetaIndex; i >= 0; --i)
            {
                switch (children[i])
                {
                    case IWhiteSpaceSourceNode:
                        break loop;

                    case IValueSourceNode { Value: ['@', ..] }:
                        sectionHasAnchor = true;
                        break loop;
                }
            }
        }
        if (!sectionHasAnchor && nextNodeMetaIndex != -1)
        {
            loop: for (int i = nextNodeMetaIndex; i < children.Length; ++i)
            {
                switch (children[i])
                {
                    case IWhiteSpaceSourceNode:
                        break loop;

                    case IValueSourceNode { Value: ['@', ..] } v:
                        if (v == valueNode)
                            continue;
                        sectionHasAnchor = true;
                        break loop;
                }
            }
        }

        int maxRarity = 0;

        ReadOnlySpan<char> alreadyTyped = alreadyTypedPortion.Span;
        if (!sectionHasAnchor)
        {
            ReadOnlySpan<char> search = alreadyTyped.IsEmpty || alreadyTyped[0] != '@' ? alreadyTyped : alreadyTyped[1..];
            for (DatType? t = type.BaseType; t != null; t = t.BaseType)
            {
                ImmutableArray<DatProperty> properties = t.GetPropertyArray(propContext);
                foreach (DatProperty property in properties)
                {
                    if (!search.IsEmpty && !property.Key.Contains(search, StringComparison.OrdinalIgnoreCase))
                        continue;


                    AutoCompleteResult result;
                    if (property.Key.Length == 0)
                    {
                        result = new AutoCompleteResult("@", AutoCompleteResultType.Value, valueNode, in keyContext)
                        {
                            InlineDescription = property.Owner.TypeName.GetTypeName() + " (root)",
                            Description = string.Format(Resources.AutoComplete_Desc_Orderfile_Anchor, property.Owner.TypeName.GetTypeName(), "[root]")
                        };
                    }
                    else
                    {
                        result = new AutoCompleteResult("@" + property.Key, AutoCompleteResultType.Value, valueNode, in keyContext)
                        {
                            InlineDescription = property.Owner.TypeName.GetTypeName() + "." + property.Key,
                            Description = string.Format(Resources.AutoComplete_Desc_Orderfile_Anchor, property.Owner.TypeName.GetTypeName(), property.Key)
                        };
                    }

                    result.SortingKey = (property.Rarity + 1).ToString("D5", CultureInfo.InvariantCulture);
                    maxRarity = Math.Max(maxRarity, property.Rarity + 2);
                    result.ValueType = this;
                    result.SearchKey = !alreadyTyped.IsEmpty && alreadyTyped[0] != '@' ? property.Key : null;

                    results.Add(result);
                }
            }
        }

        HashSet<string> containedKeys = new HashSet<string>(
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_0_OR_GREATER || NET472_OR_GREATER
            listNode.Count
#endif
        );

        foreach (ISourceNode child in listNode.Children)
        {
            if (child != valueNode && child is IValueSourceNode v && v.Value != "_" && !v.Value.StartsWith('@'))
            {
                containedKeys.Add(v.Value);
            }
        }

        int maxRarity2 = maxRarity;
        foreach (DatProperty property in type.GetPropertyArray(propContext))
        {
            AddProperty(property, results, alreadyTyped, containedKeys, maxRarity, valueNode, in keyContext);
            maxRarity2 = Math.Max(maxRarity2, property.Rarity + 1);
        }

        foreach (DatProperty property in type.GetPropertyArray(
                     propContext == SpecPropertyContext.Property ? SpecPropertyContext.Localization : SpecPropertyContext.Property
                ))
        {
            if (property.Type.TrimmingBehavior >= PropertySearchTrimmingBehavior.CreatesOtherPropertiesInLinkedFiles)
            {
                AddProperty(property, results, alreadyTyped, containedKeys, maxRarity2, valueNode, in keyContext);
            }
        }
    }

    private void AddProperty(
        DatProperty property,
        IList<AutoCompleteResult> results,
        ReadOnlySpan<char> alreadyTyped,
        HashSet<string> containedKeys,
        int maxRarity,
        ISourceNode? valueNode,
        in AutoCompleteContext keyContext)
    {
        if (!alreadyTyped.IsEmpty && !property.Key.Contains(alreadyTyped, StringComparison.OrdinalIgnoreCase))
            return;

        if (containedKeys.Contains(property.Key))
            return;

        string sortingKey = (maxRarity + property.Rarity).ToString("D5", CultureInfo.InvariantCulture);

        AutoCompleteResult result = new AutoCompleteResult(property.Key, AutoCompleteResultType.Value, valueNode, in keyContext)
        {
            InlineDescription = property.Type.TryGetConcreteType(out IType? t) ? t.DisplayName : null,
            Description = (property.MarkdownDescription ?? property.Description)
                .GetConcreteValueOrDefault(Optional<string>.Null).Value,
            DescriptionIsMarkdown = property.MarkdownDescription != null,
            ValueType = this,
            SortingKey = sortingKey
        };

        if (property.Key.Length == 0)
        {
            result.UnformattedLabel = "[root]";
            result.SearchKey = "\"\"";
        }

        results.Add(result);
    }
}