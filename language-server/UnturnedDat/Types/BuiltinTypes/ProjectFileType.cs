using System;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Text.Json;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Types;

/// <summary>
/// Type used to provide language server support for <see cref="ProjectFile"/> files (<c>.udatproj</c>).
/// </summary>
[SpecificationType(FactoryMethod = nameof(Create))]
#if NET5_0_OR_GREATER
[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.NonPublicMethods)]
#endif
public class ProjectFileType : DatFileType
{
    public const string TypeId = "UnturnedDat.Data.Types.ProjectFileType, DanielWillett.UnturnedDat";
    public const string GuidStyleTypeId = "UnturnedDat.Data.Project.GuidStyle, DanielWillett.UnturnedDat";
    public const string KeywordCasingTypeId = "UnturnedDat.Data.Project.KeywordCasingStyle, DanielWillett.UnturnedDat";

    internal static GuidStyle[] GuidStyleEnumMap =
    [
        GuidStyle.NormalLower,
        GuidStyle.NormalUpper,
        GuidStyle.DashesLower,
        GuidStyle.DashesUpper,
        GuidStyle.BracesLower,
        GuidStyle.BracesUpper,
        GuidStyle.ParenthesisLower,
        GuidStyle.ParenthesisUpper,
        GuidStyle.HexLower,
        GuidStyle.HexUpper
    ];

    internal static KeywordCasingStyle[] KeywordCasingEnumMap =
    [
        KeywordCasingStyle.LowerCase,
        KeywordCasingStyle.ProperCase
    ];

    internal ProjectFileType(IDatSpecificationReadContext context) : base(new QualifiedType(TypeId, true), null, default)
    {
        ImmutableArray<DatProperty>.Builder builder = ImmutableArray.CreateBuilder<DatProperty>();

        JsonElement none = default;
        DisplayNameIntl = Resources.Type_Name_ProjectFile;
        // todo FileSchema.Docs = ???;

        // todo: PathType instead of StringType
        DatProperty orderfile = DatProperty.Create("Orderfile", StringType.Instance, this, none, SpecPropertyContext.Property);
        orderfile.Description = Value.Create("Relative or absolute path to a file defining the order of properties for files in this project.", StringType.Instance);
        orderfile.DefaultValue = Value.Null(StringType.Instance);
        builder.Add(orderfile);

        DatEnumType guidStyleEnumType = CreateEnumType(
            new QualifiedType(GuidStyleTypeId, true),
            false,
            none,
            this,
            context
        );

        guidStyleEnumType.CaseSensitive = true;
        guidStyleEnumType.DisplayNameIntl = "GUID Style";

        ImmutableArray<DatEnumValue>.Builder values = ImmutableArray.CreateBuilder<DatEnumValue>(10);

        {
            DatEnumValue tempValue = DatEnumValue.Create("n", 0, guidStyleEnumType, none);
            tempValue.Description = "32 lowercase digits: `0123456789abcdef0123456789abcdef`";
            tempValue.Abbreviation = "0123456789abcdef0123456789abcdef";
            values.Add(tempValue);

            tempValue = DatEnumValue.Create("N", 1, guidStyleEnumType, none);
            tempValue.Description = "32 uppercase digits: `0123456789ABCDEF0123456789ABCDEF`";
            tempValue.Abbreviation = "0123456789ABCDEF0123456789ABCDEF";
            values.Add(tempValue);

            tempValue = DatEnumValue.Create("d", 2, guidStyleEnumType, none);
            tempValue.Description = "32 lowercase digits separated by hyphens: `01234567-89ab-cdef-0123-456789abcdef`";
            tempValue.Abbreviation = "01234567-89ab-cdef-0123-456789abcdef";
            values.Add(tempValue);

            tempValue = DatEnumValue.Create("D", 3, guidStyleEnumType, none);
            tempValue.Description = "32 uppercase digits separated by hyphens: `01234567-89AB-CDEF-0123-456789ABCDEF`";
            tempValue.Abbreviation = "01234567-89AB-CDEF-0123-456789ABCDEF";
            values.Add(tempValue);

            tempValue = DatEnumValue.Create("b", 4, guidStyleEnumType, none);
            tempValue.Description = "32 lowercase digits separated by hyphens, enclosed in braces: `{01234567-89ab-cdef-0123-456789abcdef}`";
            tempValue.Abbreviation = "{01234567-89ab-cdef-0123-456789abcdef}";
            values.Add(tempValue);

            tempValue = DatEnumValue.Create("B", 5, guidStyleEnumType, none);
            tempValue.Description = "32 uppercase digits separated by hyphens, enclosed in braces: `{01234567-89AB-CDEF-0123-456789ABCDEF}`";
            tempValue.Abbreviation = "{01234567-89AB-CDEF-0123-456789ABCDEF}";
            values.Add(tempValue);

            tempValue = DatEnumValue.Create("p", 6, guidStyleEnumType, none);
            tempValue.Description = "32 lowercase digits separated by hyphens, enclosed in parentheses: `(01234567-89ab-cdef-0123-456789abcdef)`";
            tempValue.Abbreviation = "(01234567-89ab-cdef-0123-456789abcdef)";
            values.Add(tempValue);

            tempValue = DatEnumValue.Create("P", 7, guidStyleEnumType, none);
            tempValue.Description = "32 uppercase digits separated by hyphens, enclosed in parentheses: `(01234567-89AB-CDEF-0123-456789ABCDEF)`";
            tempValue.Abbreviation = "(01234567-89AB-CDEF-0123-456789ABCDEF)";
            values.Add(tempValue);

            tempValue = DatEnumValue.Create("x", 8, guidStyleEnumType, none);
            tempValue.Description = "Four lowercase hexadecimal values enclosed in braces, where the fourth value is a subset of eight hexadecimal values that is also enclosed in braces: `{0x01234567,0x89ab,0xcdef,{0x01,0x23,0x45,0x67,0x89,0xab,0xcd,0xef}}`";
            tempValue.Abbreviation = "{0x01234567,0x89ab,0xcdef,{0x01,0x23,0x45,0x67,0x89,0xab,0xcd,0xef}}";
            values.Add(tempValue);

            tempValue = DatEnumValue.Create("X", 9, guidStyleEnumType, none);
            tempValue.Description = "Four uppercase hexadecimal values enclosed in braces, where the fourth value is a subset of eight hexadecimal values that is also enclosed in braces: `{0X01234567,0X89AB,0XCDEF,{0X01,0X23,0X45,0X67,0X89,0XAB,0XCD,0XEF}}`";
            tempValue.Abbreviation = "{0X01234567,0X89AB,0XCDEF,{0X01,0X23,0X45,0X67,0X89,0XAB,0XCD,0XEF}}";
            values.Add(tempValue);
        }

        guidStyleEnumType.Values = values.MoveToImmutable();

        DatProperty guidStyle = DatProperty.Create("Guid_Style", guidStyleEnumType, this, none, SpecPropertyContext.Property);
        guidStyle.Description = Value.Create("The style to use for generated GUIDs.", StringType.Instance);
        guidStyle.DefaultValue = guidStyleEnumType.Values[0];
        builder.Add(guidStyle);

        DatProperty language = DatProperty.Create("Language", StringType.Instance, this, none, SpecPropertyContext.Property);
        language.Description = Value.Create("The preferred language to use for resolving localization properties. Defaults to \"English\".", StringType.Instance);
        language.DefaultValue = Value.Create("English", StringType.Instance);
        builder.Add(language);

        DictionaryTypeArgs<ushort> baseIdArgs = new DictionaryTypeArgs<ushort>() { DefaultValue = UInt16Type.Null, RequireKeyType = true };
        DictionaryType<DatEnumValue, ushort> baseIdType = DictionaryType.Create(in baseIdArgs, AssetCategory.Instance, UInt16Type.Instance);
        DatProperty baseIds = DatProperty.Create("Base_IDs", baseIdType, this, none, SpecPropertyContext.Property);
        baseIds.Description = Value.Create("The starting ID for each category.", StringType.Instance);
        baseIds.DefaultValue = Value.Create(EquatableArray<DictionaryPair<ushort>>.Empty, baseIdType);
        builder.Add(baseIds);


        DatEnumType keywordCasingEnumType = CreateEnumType(
            new QualifiedType(KeywordCasingTypeId, true),
            false,
            none,
            this,
            context
        );

        keywordCasingEnumType.CaseSensitive = true;
        keywordCasingEnumType.DisplayNameIntl = "Keyword Casing Style";

        values = ImmutableArray.CreateBuilder<DatEnumValue>(2);

        {
            DatEnumValue tempValue = DatEnumValue.Create("lower-case", 0, keywordCasingEnumType, none);
            tempValue.Abbreviation = tempValue.Description = "True, False, This";
            values.Add(tempValue);
            
            tempValue = DatEnumValue.Create("proper-case", 1, keywordCasingEnumType, none);
            tempValue.Abbreviation = tempValue.Description = "true, false, this";
            values.Add(tempValue);
        }

        keywordCasingEnumType.Values = values.MoveToImmutable();

        DatProperty keywordCasingStyle = DatProperty.Create("Keyword_Casing", keywordCasingEnumType, this, none, SpecPropertyContext.Property);
        keywordCasingStyle.Description = Value.Create("The style to use for keywords like \"True\", \"False\", and \"This\".", StringType.Instance);
        keywordCasingStyle.DefaultValue = keywordCasingEnumType.Values[0];
        builder.Add(keywordCasingStyle);

#if DEBUG
        // properties used to debug things
        /*
        ListTypeArgs<int, DatEnumValue> testList = new ListTypeArgs<int, DatEnumValue>()
        {
            RequireUniqueValues = false,
            Mode = ListMode.ModernList
        };
        DatProperty testProp = DatProperty.Create("Test_List", ListType.Create(in testList, AssetCategory.Instance), this, none, SpecPropertyContext.Property);
        builder.Add(testProp);
        */
#endif
        Properties = builder.MoveToImmutableOrCopy();
    }

    /// <summary>
    /// Factory method for the <see cref="ProjectFileType"/> type.
    /// </summary>
    private static ProjectFileType Create(in SpecificationTypeFactoryArgs args)
    {
        return new ProjectFileType(args.Context);
    }

    /// <exception cref="InvalidEnumArgumentException"/>
    public static string GuidToString(Guid guid, GuidStyle style)
    {
        return style switch
        {
            GuidStyle.NormalLower => guid.ToString("N"),
            GuidStyle.NormalUpper => guid.ToString("N").ToUpperInvariant(),
            GuidStyle.DashesLower => guid.ToString("D"),
            GuidStyle.DashesUpper => guid.ToString("D").ToUpperInvariant(),
            GuidStyle.BracesLower => guid.ToString("B"),
            GuidStyle.BracesUpper => guid.ToString("B").ToUpperInvariant(),
            GuidStyle.ParenthesisLower => guid.ToString("P"),
            GuidStyle.ParenthesisUpper => guid.ToString("P").ToUpperInvariant(),
            GuidStyle.HexLower => guid.ToString("X"),
            GuidStyle.HexUpper => guid.ToString("X").ToUpperInvariant(),
            _ => throw new InvalidEnumArgumentException(nameof(style), (int)style, typeof(GuidStyle))
        };
    }

    /// <summary>
    /// Attempts to parse a <see cref="GuidStyle"/> value from it's letter or config enum value.
    /// </summary>
    public static bool TryParseGuidType(ReadOnlySpan<char> str, out GuidStyle type)
    {
        ReadOnlySpan<char> span = str.Trim();

        switch (span.Length)
        {
            case 1:
                switch (span[0])
                {
                    case 'n':
                        type = GuidStyle.NormalLower;
                        return true;
                    case 'N':
                        type = GuidStyle.NormalUpper;
                        return true;
                    case 'd':
                        type = GuidStyle.DashesLower;
                        return true;
                    case 'D':
                        type = GuidStyle.DashesUpper;
                        return true;
                    case 'b':
                        type = GuidStyle.BracesLower;
                        return true;
                    case 'B':
                        type = GuidStyle.BracesUpper;
                        return true;
                    case 'p':
                        type = GuidStyle.ParenthesisLower;
                        return true;
                    case 'P':
                        type = GuidStyle.ParenthesisUpper;
                        return true;
                    case 'x':
                        type = GuidStyle.HexLower;
                        return true;
                    case 'X':
                        type = GuidStyle.HexUpper;
                        return true;
                    default:
                        type = 0;
                        return false;
                }

            case 32:
                type = span[10] == 'A' ? GuidStyle.NormalUpper : GuidStyle.NormalLower;
                return true;

            case 36:
                type = span[11] == 'A' ? GuidStyle.DashesUpper : GuidStyle.DashesLower;
                return true;

            case 38:
                bool isUpper = span[12] == 'A';
                switch (span[0])
                {
                    case '{':
                        type = isUpper ? GuidStyle.BracesUpper : GuidStyle.BracesLower;
                        return true;

                    case '(':
                        type = isUpper ? GuidStyle.ParenthesisUpper : GuidStyle.ParenthesisLower;
                        return true;

                    default:
                        type = 0;
                        return false;
                }

            case 68:
                type = span[16] == 'A' ? GuidStyle.HexUpper : GuidStyle.HexLower;
                return true;

            default:
                type = 0;
                return false;
        }
    }

    /// <summary>
    /// Attempts to parse a <see cref="KeywordCasingStyle"/> value from it's config enum value.
    /// </summary>
    public static bool TryParseKeywordStyle(ReadOnlySpan<char> str, out KeywordCasingStyle style)
    {
        if (str.Equals("lower-case", StringComparison.OrdinalIgnoreCase))
        {
            style = KeywordCasingStyle.LowerCase;
            return true;
        }
        if (str.Equals("proper-case", StringComparison.OrdinalIgnoreCase))
        {
            style = KeywordCasingStyle.ProperCase;
            return true;
        }

        style = 0;
        return false;
    }
}