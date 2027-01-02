using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Types;

/// <summary>
/// An assembly-qualified CLR type name.
/// It can either be formatted as a string or an object.
/// <para>Example: <c>LevelAsset.Default_Game_Mode</c></para>
/// <code>
/// // string
/// Prop SDG.Unturned.SurvivalGameMode, Assembly-CSharp
///
/// // object
/// Prop
/// {
///     Type SDG.Unturned.SurvivalGameMode, Assembly-CSharp
/// }
/// </code>
/// <para>
/// Supports the following properties:
/// <list type="bullet">
///     <item><c><see cref="TypeReferenceKind"/> Mode</c> - Whether to parse the type as a string (default) or an object.</item>
///     <item><c><see cref="QualifiedType"/> BaseType</c> - Defines a type that all types should be assignable to.</item>
///     <item><c><see cref="QualifiedType"/>[] BaseTypes</c> - Defines a list of types one of which all types should be assignable to.</item>
///     <item><c><see cref="QualifiedType"/> EnumType</c> - Optional enum type that can be used to parse types via <see cref="DatEnumValue.CorrespondingType"/>.</item>
///     <item><c><see cref="AssetDatPropertyPositionExpectation"/> EnumPosition</c> - What position is required for the enum to be parsed. This defaults to the same as the property its defined on.</item>
/// </list>
/// </para>
/// </summary>
public sealed class TypeReferenceType :
    BaseType<QualifiedType, TypeReferenceType>,
    ITypeParser<QualifiedType>,
    ITypeFactory,
    IReferencingType,
    IValueMetadataProviderType<QualifiedType>,
    IAutoCompleteProviderType,
    IValueAutoCompleteProvider
{
    /// <summary>
    /// Gets the default instance for a <see cref="TypeReferenceType"/>.
    /// </summary>
    [field: MaybeNull]
    public static TypeReferenceType Instance => field ??= new TypeReferenceType();

    /// <summary>
    /// Type ID of this type (<see cref="TypeReferenceType"/>).
    /// </summary>
    public const string TypeId = "TypeReference";

    private readonly OneOrMore<QualifiedType> _baseTypes;
    private readonly DatEnumType? _enumType;
    private readonly AssetDatPropertyPositionExpectation? _enumPosition;

    /// <summary>
    /// Factory used to create this type.
    /// </summary>
    public static ITypeFactory Factory => Instance;

    /// <inheritdoc />
    public override string Id => TypeId;

    /// <inheritdoc />
    public override string DisplayName { get; }

    /// <summary>
    /// Type of syntax to accept.
    /// </summary>
    public TypeReferenceKind Kind { get; }

    /// <summary>
    /// Whether or not this kind of type reference is case-sensitive.
    /// </summary>
    public bool IsCaseSensitive => Kind == TypeReferenceKind.Object;

    /// <inheritdoc />
    public OneOrMore<IType> ReferencedTypes => _enumType == null ? OneOrMore<IType>.Null : new OneOrMore<IType>(_enumType);

    /// <inheritdoc />
    public override ITypeParser<QualifiedType> Parser => this;

    public TypeReferenceType() : this(TypeReferenceKind.String, OneOrMore<QualifiedType>.Null) { }

    public TypeReferenceType(TypeReferenceKind kind, OneOrMore<QualifiedType> baseTypes) : this(kind, baseTypes, null!, null!, QualifiedType.None) { }
    public TypeReferenceType(TypeReferenceKind kind, OneOrMore<QualifiedType> baseTypes, DatProperty owner, IDatSpecificationReadContext context, QualifiedType enumType, AssetDatPropertyPositionExpectation? enumPosition = null)
    {
        if (kind is < TypeReferenceKind.String or > TypeReferenceKind.Object)
            throw new InvalidEnumArgumentException(nameof(kind), (int)kind, typeof(TypeReferenceKind));
        if (!enumType.IsNull && context == null)
            throw new ArgumentNullException(nameof(context));
        if (!enumType.IsNull && owner == null)
            throw new ArgumentNullException(nameof(owner));

        Kind = kind;
        _baseTypes = baseTypes;
        if (!enumType.IsNull)
        {
            _enumType = context.GetOrReadType(owner, enumType) as DatEnumType;
            if (_enumType == null)
            {
                throw new InvalidOperationException(string.Format(Resources.JsonException_PropertyTypeNotFound, enumType.Type, owner.FullName + ".Type.EnumType"));
            }
        }

        DisplayName = AssetReferenceHelper.GetDisplayName(baseTypes, Resources.Type_Name_TypeReference, Resources.Type_Name_TypeReference_Type, isAsset: false);
        if (_enumType != null)
        {
            DisplayName = string.Format(Resources.Type_Name_TypeReference_TypeOrEnum, _enumType.DisplayName, DisplayName);
            _enumPosition = enumPosition;
        }
    }

    public bool TryParse(ref TypeParserArgs<QualifiedType> args, ref FileEvaluationContext ctx, out Optional<QualifiedType> value)
    {
        value = Optional<QualifiedType>.Null;

        switch (args.ValueNode)
        {
            default:
                if (args.MissingValueBehavior != TypeParserMissingValueBehavior.FallbackToDefaultValue)
                {
                    args.DiagnosticSink?.UNT2004_NoValue(ref args, args.ParentNode);
                    break;
                }

                return TypeParsers.TryApplyMissingValueBehaviorToNullValue(ref args, ref ctx, out value);

            case IListSourceNode l:
                args.DiagnosticSink?.UNT2004_ListInsteadOfValue(ref args, l, args.Type);
                break;

            case IValueSourceNode v:
                if (!TryParseTypeRefValue(ref args, ref ctx, v.Value, out QualifiedType type))
                {
                    args.DiagnosticSink?.UNT2004_Generic(ref args, v.Value, args.Type);
                    break;
                }

                value = type;
                args.Result = TypeParserResult.Successful;
                return true;

            case IDictionarySourceNode d:
                if (Kind != TypeReferenceKind.Object)
                {
                    args.DiagnosticSink?.UNT2004_TypeReferenceStringOnly(ref args, args.Type, args.ParentNode);
                    break;
                }

                if (!d.TryGetProperty("Type", out IPropertySourceNode? typeNode))
                {
                    args.DiagnosticSink?.UNT1007(ref args, d, "Type");
                    break;
                }

                args.CreateSubTypeParserArgs(out TypeParserArgs<QualifiedType> typeArgs, typeNode.Value, typeNode, this, LegacyExpansionFilter.Modern);
                switch (typeNode.Value)
                {
                    default:
                        args.DiagnosticSink?.UNT2004_NoValue(ref typeArgs, typeNode);
                        break;

                    case IListSourceNode list:
                        args.DiagnosticSink?.UNT2004_ListInsteadOfValue(ref typeArgs, list, this);
                        break;

                    case IDictionarySourceNode dict:
                        args.DiagnosticSink?.UNT2004_DictionaryInsteadOfValue(ref typeArgs, dict, this);
                        break;

                    case IValueSourceNode typeValue:
                        if (!TryParseTypeRefValue(ref typeArgs, ref ctx, typeValue.Value, out type))
                        {
                            args.DiagnosticSink?.UNT2004_Generic(ref typeArgs, typeValue.Value, args.Type);
                            args.Result = TypeParserResult.Failed;
                            return false;
                        }

                        value = type;
                        args.Result = TypeParserResult.Successful;
                        return true;
                }

                break;
        }

        args.Result = TypeParserResult.Failed;
        return false;
    }

    private static readonly char[] InvalidTypeChars = [ '\\', ':', '/' ];

#pragma warning disable CS8500
    private bool TryParseTypeRefValue(ref TypeParserArgs<QualifiedType> args, ref FileEvaluationContext ctx, string value, out QualifiedType type)
    {
        QualifiedType typeValue;
        bool couldBeBadEnum = false;
        if (!QualifiedType.ExtractParts(value.AsSpan(), out ReadOnlySpan<char> typeName, out ReadOnlySpan<char> asmName)
            && ShouldParseEnum(ref ctx))
        {
            if (_enumType.TryParse(value.AsSpan(), out DatEnumValue? enumValue))
            {
                QualifiedType correspondingType = enumValue.CorrespondingType;
                typeValue = correspondingType;
                goto checkBaseTypes;
            }

            couldBeBadEnum = true;
        }

        if (Kind == TypeReferenceKind.String && (typeName.IsEmpty || value.IndexOfAny(InvalidTypeChars) >= 0))
        {
            if (couldBeBadEnum)
                args.DiagnosticSink?.UNT1014(ref args, value);
            else
                args.DiagnosticSink?.UNT2004_Generic(ref args, value, this);
            type = QualifiedType.None;
            return false;
        }

        if (asmName.IsEmpty)
        {
            if (!typeName.StartsWith("SDG", StringComparison.Ordinal))
            {
                args.DiagnosticSink?.UNT1023(ref args);
            }

            const int defaultAssemblyNameLen = 15;
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
            unsafe
            {
                ConcatAssemblyNameState state;
                state.Ptr = &typeName;
                typeValue = new QualifiedType(
                    string.Create(typeName.Length + defaultAssemblyNameLen + 2,
                        state,
                        (span, state) =>
                        {
                            state.Ptr->CopyTo(span);
                            int l = state.Ptr->Length;
                            span[l] = ',';
                            span[l + 1] = ' ';
                            ReadOnlySpan<char> defaultAssemblyName = "Assembly-CSharp";
                            defaultAssemblyName.CopyTo(span.Slice(l + 2));
                        }), isCaseInsensitive: !IsCaseSensitive
                    );
            }
#else
            ReadOnlySpan<char> defaultAssemblyName = "Assembly-CSharp";
            Span<char> newTypeName = stackalloc char[typeName.Length + defaultAssemblyNameLen + 2];
            typeName.CopyTo(newTypeName);
            newTypeName[typeName.Length] = ',';
            newTypeName[typeName.Length + 1] = ' ';
            defaultAssemblyName.CopyTo(newTypeName.Slice(typeName.Length + 2));
            typeValue = new QualifiedType(newTypeName.ToString(), isCaseInsensitive: !IsCaseSensitive);
#endif
        }
        else
        {
            typeValue = new QualifiedType(value, !IsCaseSensitive);
        }

    checkBaseTypes:
        if (args.DiagnosticSink != null && !_baseTypes.IsNull)
        {
            InverseTypeHierarchy parents = ctx.Services.Database.Information.GetParentTypes(typeValue);
            if (couldBeBadEnum && !parents.IsValid)
            {
                args.DiagnosticSink?.UNT1014(ref args, typeValue.Type);
            }
            else if (!parents.IsValid || !_baseTypes.Any(x => Array.IndexOf(parents.ParentTypes, x) >= 0))
            {
                args.DiagnosticSink?.UNT103(ref args, typeValue.GetTypeName(), string.Join(", ", _baseTypes.Select(x => x.GetTypeName())));
            }
        }

        type = typeValue;
        return true;
    }
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
    private unsafe struct ConcatAssemblyNameState
    {
        public ReadOnlySpan<char>* Ptr;
    }
#endif
#pragma warning restore CS8500

    #region JSON

    public bool TryReadValueFromJson<TDataRefReadContext>(in JsonElement json,
        out Optional<QualifiedType> value,
        IType<QualifiedType> valueType,
        IDatSpecificationReadContext readContext,
        ref TDataRefReadContext dataRefContext) where TDataRefReadContext : IDataRefReadContext?
    {
        return TypeParsers.QualifiedType.TryReadValueFromJson(in json, out value, valueType, readContext, ref dataRefContext);
    }

    public void WriteValueToJson(Utf8JsonWriter writer, QualifiedType value, IType<QualifiedType> valueType, JsonSerializerOptions options)
    {
        TypeParsers.QualifiedType.WriteValueToJson(writer, value, valueType, options);
    }

    IType ITypeFactory.CreateType(in JsonElement typeDefinition, string typeId, IDatSpecificationReadContext spec, DatProperty owner, string context)
    {
        if (typeDefinition.ValueKind == JsonValueKind.String)
        {
            return Instance;
        }

        TypeReferenceKind mode = default;
        if (typeDefinition.TryGetProperty("Mode"u8, out JsonElement element) && element.ValueKind != JsonValueKind.Null)
        {
            if (!Enum.TryParse(element.GetString(), ignoreCase: true, out mode))
            {
                throw new JsonException(
                    string.Format(
                        Resources.JsonException_FailedToParseEnum,
                        nameof(TypeReferenceKind),
                        element.GetString(),
                        context.Length != 0 ? $"{owner.FullName}.{context}.Mode" : $"{owner.FullName}.Mode"
                    )
                );
            }
        }

        QualifiedType enumType;
        OneOrMore<QualifiedType> baseTypes;
        if (typeDefinition.TryGetProperty("BaseType"u8, out element)
            && element.ValueKind != JsonValueKind.Null)
        {
            baseTypes = new OneOrMore<QualifiedType>(new QualifiedType(element.GetString()!, isCaseInsensitive: true).Normalized);
        }
        else if (typeDefinition.TryGetProperty("BaseTypes"u8, out element)
                 && element.ValueKind != JsonValueKind.Null)
        {
            int len = element.GetArrayLength();
            QualifiedType[] arr = new QualifiedType[len];
            for (int i = 0; i < len; ++i)
            {
                arr[i] = new QualifiedType(element[i].GetString()!, isCaseInsensitive: true).Normalized;
            }

            baseTypes = new OneOrMore<QualifiedType>(arr);
        }
        else
        {
            baseTypes = OneOrMore<QualifiedType>.Null;
        }

        if (typeDefinition.TryGetProperty("EnumType"u8, out element) && element.ValueKind != JsonValueKind.Null)
        {
            enumType = new QualifiedType(element.GetString()!, isCaseInsensitive: true).Normalized;
        }
        else
        {
            enumType = QualifiedType.None;
        }

        if (!enumType.IsNull)
        {
            AssetDatPropertyPositionExpectation? enumPosition = null;
            if (typeDefinition.TryGetProperty("EnumPosition"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                if (!Enum.TryParse(element.GetString(), ignoreCase: true, out AssetDatPropertyPositionExpectation enumPos))
                {
                    throw new JsonException(
                        string.Format(
                            Resources.JsonException_FailedToParseEnum,
                            nameof(AssetDatPropertyPositionExpectation),
                            element.GetString(),
                            context.Length != 0 ? $"{owner.FullName}.{context}.EnumPosition" : $"{owner.FullName}.EnumPosition"
                        )
                    );
                }

                enumPosition = enumPos;
            }

            return new TypeReferenceType(mode, baseTypes, owner, spec, enumType, enumPosition);
        }

        return baseTypes.IsNull && mode == TypeReferenceKind.String ? Instance : new TypeReferenceType(mode, baseTypes);
    }

    public override void WriteToJson(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        if (_enumType == null && _baseTypes.IsNull && Kind == TypeReferenceKind.String && !_enumPosition.HasValue)
        {
            writer.WriteStringValue(Id);
            return;
        }

        writer.WriteStartObject();

        WriteTypeName(writer);

        if (Kind != TypeReferenceKind.String)
        {
            writer.WriteString("Mode"u8, Kind.ToString());
        }

        if (!_baseTypes.IsNull)
        {
            if (_baseTypes.IsSingle)
            {
                writer.WriteString("BaseType"u8, _baseTypes[0].Type);
            }
            else
            {
                writer.WritePropertyName("BaseTypes"u8);
                writer.WriteStartArray();
                foreach (QualifiedType t in _baseTypes)
                    writer.WriteStringValue(t.Type);
                writer.WriteEndArray();
            }
        }

        if (_enumType != null)
        {
            writer.WriteString("EnumType"u8, _enumType.TypeName.Type);

            if (_enumPosition.HasValue)
            {
                writer.WriteString("EnumPosition"u8, _enumPosition.Value.ToString());
            }
        }

        writer.WriteEndObject();
    }

    #endregion

    public bool PopulateMetadata(
        IAnyValueSourceNode? node,
        ref FileEvaluationContext ctx,
        ValueMetadata<QualifiedType> metadata,
        ValueMetadataIncludes includes)
    {
        if (node is not IValueSourceNode valueNode || !ShouldParseEnum(ref ctx))
            return false;

        string val = valueNode.Value;
        if (val.IndexOf('.') >= 0)
            return false;

        if (!_enumType.TryParse(val, out DatEnumValue? value)
            || value.Owner is not IValueMetadataProviderType<DatEnumValue> valueHoverProvider
            || value.CorrespondingType.IsNull)
        {
            return false;
        }

        ValueMetadata<DatEnumValue> metadata2 = new ValueMetadata<DatEnumValue>(value.Owner, value);
        bool populate = valueHoverProvider.PopulateMetadata(node, ref ctx, metadata2, includes);
        if (!populate)
            return false;

        metadata.CopyDetailsFrom(metadata2);
        metadata.CorrespondingType = value.CorrespondingType;
        return true;
    }

    protected override bool Equals(TypeReferenceType other)
    {
        return other.Kind == Kind && (_enumType?.Equals(other._enumType) ?? other._enumType == null) && other._baseTypes.Equals(_baseTypes);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(1167138807, Kind, _enumType, _baseTypes.Value, _enumPosition.GetValueOrDefault());
    }

    [MemberNotNullWhen(true, nameof(_enumType))]
    private bool ShouldParseEnum(ref FileEvaluationContext ctx)
    {
        if (_enumType == null)
            return false;

        if (!_enumPosition.HasValue)
            return true;

        return _enumPosition.Value.IsValidPosition(ctx.RootPosition, ctx.FileHasAssetDictionary, ctx.FileHasMetadataDictionary);
    }

    public void GetValueAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        ISourceNode? valueNode,
        IParentSourceNode parentNode,
        int insertIndex,
        in AutoCompleteContext keyContext)
    {
        int startIndex = results.Count;

        HashSet<QualifiedType>? alreadyUsed = null;
        if (ShouldParseEnum(ref ctx))
        {
            _enumType.GetValueAutoCompleteCandidates(
                ref ctx, results, alreadyTypedPortion, valueNode, parentNode, insertIndex, in keyContext
            );

            if (startIndex != results.Count)
            {
                alreadyUsed = new HashSet<QualifiedType>();
                for (int i = startIndex; i < results.Count; ++i)
                {
                    // don't show types that have already been added as enums.
                    AutoCompleteResult result = results[i];
                    if (result.Value is not DatEnumValue { CorrespondingType.Type.Length: > 0 } enumVal)
                        continue;

                    QualifiedType type = enumVal.CorrespondingType;
                    if (!type.IsCaseInsensitive)
                        type = type.CaseInsensitive;

                    alreadyUsed.Add(type);

                    if (ctx.Services.Database.TryFindType(type, out DatType? datType))
                    {
                        SetTypeInfo(result, datType, true);
                    }
                }
            }
        }

        ReadOnlySpan<char> alreadyTypedSpan = alreadyTypedPortion.Span;

        foreach (QualifiedType baseType in _baseTypes)
        {
            QualifiedType qt = baseType.IsCaseInsensitive ? baseType : baseType.CaseInsensitive;
            if (!ctx.Services.Database.Information.Types.TryGetValue(qt, out TypeHierarchy? hierarchy))
                continue;

            AddAutoCompleteForBaseTypesOf(ref ctx, results, alreadyTypedSpan, hierarchy, valueNode, in keyContext, alreadyUsed);
        }
    }

    private static void SetTypeInfo(AutoCompleteResult result, DatType datType, bool isEnum)
    {
        result.UnformattedLabel = datType.DisplayName;
        result.InlineDescription = isEnum ? result.Text : datType.TypeName.GetTypeName();
        result.Description = "[" + Resources.AutoCompleteViewDocsLink + "](" + datType.Docs + ")";
        result.DescriptionIsMarkdown = true;
    }

    private void AddAutoCompleteForBaseTypesOf(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlySpan<char> alreadyTypedPortion,
        TypeHierarchy hierarchy,
        ISourceNode? node,
        in AutoCompleteContext keyContext,
        HashSet<QualifiedType>? alreadyUsed)
    {
        if (!hierarchy.IsAbstract && (alreadyUsed == null || !alreadyUsed.Contains(hierarchy.Type)))
        {
            AutoCompleteResult? r = GetAutoCompleteFor(ref ctx, hierarchy.Type, node, in keyContext, alreadyTypedPortion);
            if (r != null)
                results.Add(r);
        }

        foreach (KeyValuePair<QualifiedType, TypeHierarchy> child in hierarchy.ChildTypes)
        {
            AddAutoCompleteForBaseTypesOf(ref ctx, results, alreadyTypedPortion, child.Value, node, in keyContext, alreadyUsed);
        }
    }

    private AutoCompleteResult? GetAutoCompleteFor(
        ref FileEvaluationContext ctx,
        QualifiedType baseType,
        ISourceNode? node,
        in AutoCompleteContext keyContext,
        ReadOnlySpan<char> alreadyTypedPortion
    )
    {
        if (ctx.Services.Database.TryFindType(baseType, out DatType? datType))
        {
            if (!alreadyTypedPortion.IsEmpty
                && !datType.TypeName.GetFullTypeName().AsSpan().Contains(alreadyTypedPortion, StringComparison.OrdinalIgnoreCase)
                && !datType.DisplayName.AsSpan().Contains(alreadyTypedPortion, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            // type has a data file
            AutoCompleteResult result = new AutoCompleteResult(baseType.Type, AutoCompleteResultType.Value, node, in keyContext)
            {
                UnformattedLabel = datType.DisplayName,
                ValueType = this
            };
            SetTypeInfo(result, datType, false);
            return result;
        }

        if (!alreadyTypedPortion.IsEmpty
            && !baseType.GetFullTypeName().AsSpan().Contains(alreadyTypedPortion, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        QualifiedType.ExtractParts(baseType.Type, out ReadOnlySpan<char> fullTypeName, out _);
        int index = fullTypeName.LastIndexOf('.');
        ReadOnlySpan<char> @namespace = ReadOnlySpan<char>.Empty;
        if (index > 0)
        {
            @namespace = fullTypeName[..index];
        }

        return new AutoCompleteResult(baseType.Type, AutoCompleteResultType.Value, node, in keyContext)
        {
            UnformattedLabel = baseType.GetTypeName(),
            InlineDescription = @namespace.IsEmpty ? null : @namespace.ToString(),
            ValueType = this
        };
    }

    IAutoCompleteProvider IAutoCompleteProviderType.AutoCompleteProvider => this;
}

/// <summary>
/// Specifies how a <see cref="TypeReferenceType"/> is parsed.
/// </summary>
public enum TypeReferenceKind
{
    /// <summary>
    /// String-only. This type of TypeReference is case-insensitive.
    /// <code>
    /// Prop SDG.Unturned.SurvivalGameMode, Assembly-CSharp
    /// </code>
    /// </summary>
    /// <remarks>Corresponds to the <c>DatValueEx.ParseType</c> extension method.</remarks>
    String,

    /// <summary>
    /// String or object. This type of TypeReference is case-sensitive.
    /// <code>
    /// Prop SDG.Unturned.SurvivalGameMode, Assembly-CSharp
    ///
    /// // or
    /// 
    /// Prop
    /// {
    ///     Type SDG.Unturned.SurvivalGameMode, Assembly-CSharp
    /// }
    /// </code>
    /// </summary>
    /// <remarks>Corresponds to the <c>TypeReference&lt;T&gt;</c> type in-game.</remarks>
    Object
}