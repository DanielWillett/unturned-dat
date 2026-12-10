using System;
using System.Collections.Generic;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Types;

/// <summary>
/// A true or false value.
/// <para>Example: <c>ItemBarricadeAsset.Can_Be_Damaged</c></para>
/// <code>
/// Prop True
/// Prop False
/// </code>
/// </summary>
public sealed class BooleanType : PrimitiveType<bool, BooleanType>, IAutoCompleteProviderType, IValueAutoCompleteProvider
{
    public const string TypeId = "Boolean";

    public override string Id => TypeId;

    public override string DisplayName => Properties.Resources.Type_Name_Boolean;

    public override int GetHashCode() => 164523370;

    public void GetValueAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        ISourceNode? valueNode,
        IParentSourceNode parentNode,
        int insertIndex,
        in AutoCompleteContext keyContext)
    {
        KeywordCasingStyle casingStyle = ctx.Services.ProjectFileProvider.GetKeywordCasing(ctx.File.WorkspaceFile);
        string @true = casingStyle == KeywordCasingStyle.LowerCase ? "true" : "True";
        string @false = casingStyle == KeywordCasingStyle.LowerCase ? "false" : "False";

        int firstChar = 0;
        string? value = (valueNode as IValueSourceNode)?.Value ?? (valueNode as IPropertySourceNode)?.Key;
        if (!string.IsNullOrEmpty(value))
        {
            firstChar = value[0] is 't' or 'T' or 'y' or 'Y' or '1' ? 1 : (value[0] is 'f' or 'F' or 'n' or 'N' or '0' ? 2 : 0);
        }

        results.Add(new AutoCompleteResult(@true, AutoCompleteResultType.Value, valueNode, in keyContext)
        {
            InlineDescription = "1",
            Description = Properties.Resources.AutoComplete_Desc_Keyword_True,
            DescriptionIsMarkdown = true,
            SortingKey = firstChar switch
            {
                0 => "true",
                1 => "1",
                _ => "0"
            },
            ValueType = this,
            Value = Value.True,
            Flags = AutoCompleteFlags.Keyword | (firstChar is 0 or 2 ? AutoCompleteFlags.Preselected : 0)
        });

        results.Add(new AutoCompleteResult(@false, AutoCompleteResultType.Value, valueNode, in keyContext)
        {
            InlineDescription = "0",
            Description = Properties.Resources.AutoComplete_Desc_Keyword_False,
            DescriptionIsMarkdown = true,
            SortingKey = firstChar switch
            {
                0 => "false",
                1 => "0",
                _ => "1"
            },
            ValueType = this,
            Value = Value.False,
            Flags = AutoCompleteFlags.Keyword | (firstChar == 1 ? AutoCompleteFlags.Preselected : 0)
        });
    }

    IAutoCompleteProvider IAutoCompleteProviderType.AutoCompleteProvider => this;
}