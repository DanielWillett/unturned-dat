using System;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Project;

public class ProjectFile(string filePath)
{
    /// <summary>
    /// Whether or not this file was downloaded from the internet.
    /// </summary>
    public bool IsFromWeb { get; set; }

    public string FilePath { get; set; } = filePath;

    public string? Orderfile { get; set; }

    public GuidStyle? GuidStyle { get; set; }

    public string? PreferredLanguage { get; set; }

    public ImmutableArray<ushort?> BaseIds { get; set; }

    public KeywordCasingStyle? KeywordCasingStyle { get; set; }

    private void Reset()
    {
        PreferredLanguage = null;
        GuidStyle = null;
        Orderfile = null;
        BaseIds = default;
        KeywordCasingStyle = null;
    }

    public static bool TryReadFromFile(
        ref FileEvaluationContext ctx,
        [NotNullWhen(true)] out ProjectFile? file,
        IDiagnosticSink? diagnosticSink = null,
        IReferencedPropertySink? referencedPropertySink = null
    )
    {
        ProjectFile pj = new ProjectFile(ctx.File.WorkspaceFile.File);
        if (!pj.TryUpdateFromFile(ref ctx, diagnosticSink, referencedPropertySink))
        {
            file = null;
            return false;
        }

        file = pj;
        return true;
    }

    public bool TryUpdateFromFile(
        ref FileEvaluationContext ctx,
        IDiagnosticSink? diagnosticSink = null,
        IReferencedPropertySink? referencedPropertySink = null
    )
    {
        if (!ctx.Services.Database.FileTypes.TryGetValue(new QualifiedType(ProjectFileType.TypeId, true), out DatFileType? fileType))
        {
            ctx.Services.CreateLogger<ProjectFile>().LogWarning($"Database not yet initialized, or type {ProjectFileType.TypeId} isn't available.");
            return false;
        }

        Reset();

        foreach (DatProperty property in fileType.Properties)
        {
            if (property.TryGetValue(
                    ref ctx,
                    out IValue? value,
                    out _,
                    diagnosticSink,
                    referencedPropertySink,
                    TypeParserMissingValueBehavior.ErrorIfValueOrPropertyNotProvided
                ))
            {
                HandlePropertyValue(ref ctx, property, value);
            }
        }

        return true;
    }

    private void HandlePropertyValue(ref FileEvaluationContext ctx, DatProperty property, IValue? value)
    {
        switch (property.Key)
        {
            case "Orderfile":
                if (value.TryGetValueAs(ref ctx, out string? orderfile) && !string.IsNullOrEmpty(orderfile))
                {
                    Orderfile = orderfile;
                }

                break;

            case "Guid_Style":
                if (value.TryGetValueAs(ref ctx, out DatEnumValue? guidStyleValue) && guidStyleValue != null)
                {
                    GuidStyle = ProjectFileType.GuidStyleEnumMap[guidStyleValue.Index];
                }

                break;

            case "Language":
                if (value.TryGetValueAs(ref ctx, out string? language) && !string.IsNullOrEmpty(language))
                {
                    if (language.Length < 128)
                    {
                        Span<char> newLanguage = stackalloc char[language.Length];
                        newLanguage[0] = char.ToUpperInvariant(language[0]);
                        for (int i = 1; i < language.Length; ++i)
                            newLanguage[i] = char.ToLowerInvariant(language[i]);

                        language = newLanguage.ToString();
                    }

                    PreferredLanguage = language;
                }

                break;

            case "Base_IDs":
                if (value.TryGetValueAs(ref ctx, out Optional<EquatableArray<DictionaryPair<ushort>>> elements) && elements.HasValue)
                {
                    DictionaryPair<ushort>[] dict = elements.Value.Array;

                    int count = AssetCategoryValue.NPC.Index;

                    ImmutableArray<ushort?>.Builder array = ImmutableArray.CreateBuilder<ushort?>(count);

                    for (int i = 0; i < count; ++i)
                    {
                        AssetCategoryValue v = new AssetCategoryValue(i + 1);
                        bool added = false;
                        for (int k = 0; k < dict.Length; ++k)
                        {
                            ref DictionaryPair<ushort> pair = ref dict[k];
                            if (!string.Equals(pair.Key, v.Value, StringComparison.OrdinalIgnoreCase))
                                continue;

                            array.Add(pair.Value);
                            added = true;
                            break;
                        }

                        if (!added)
                            array.Add(null);
                    }

                    BaseIds = array.MoveToImmutable();
                }

                break;

            case "Keyword_Casing":
                if (value.TryGetValueAs(ref ctx, out DatEnumValue? keywordCasingValue) && keywordCasingValue != null)
                {
                    KeywordCasingStyle = ProjectFileType.KeywordCasingEnumMap[keywordCasingValue.Index];
                }

                break;
        }
    }
}

public enum GuidStyle
{
    NormalLower,
    NormalUpper,
    DashesLower,
    DashesUpper,
    BracesLower,
    BracesUpper,
    ParenthesisLower,
    ParenthesisUpper,
    HexLower,
    HexUpper
}

/// <summary>
/// Defines the default casing style to use for keywords like <see langword="true"/>, <see langword="false"/>, and <see langword="this"/>.
/// </summary>
public enum KeywordCasingStyle
{
    /// <summary>
    /// <c>true</c>, <c>false</c>, <c>this</c>
    /// </summary>
    LowerCase,

    /// <summary>
    /// <c>True</c>, <c>False</c>, <c>This</c>
    /// </summary>
    ProperCase
}