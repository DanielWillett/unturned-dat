using System;
using System.Collections.Generic;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Project;

namespace UnturnedDat.Data.Types;

/// <summary>
/// A 128-bit globally unique identifier (<see cref="Guid"/>). Not an asset reference.
/// <para>Example: <c>Asset.GUID</c></para>
/// <code>
/// Prop 7a85ae60118140a7a9289eeba5ac5772
/// </code>
/// </summary>
/// <remarks>This type should not be used for asset references, instead <see cref="AssetReferenceType"/> should be used instead ('AssetReferenceString').</remarks>
public sealed class GuidType : PrimitiveType<Guid, GuidType>, IAutoCompleteProviderType, IValueAutoCompleteProvider
{
    public const string TypeId = "Guid";

    public override string Id => TypeId;

    public override string DisplayName => Properties.Resources.Type_Name_Guid;

    public override int GetHashCode() => 629138186;

    public void GetValueAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        ISourceNode? valueNode,
        IParentSourceNode parentNode,
        int insertIndex,
        in AutoCompleteContext keyContext)
    {
        if (!alreadyTypedPortion.IsEmpty)
            return;

        GuidStyle guidStyle = ctx.Services.ProjectFileProvider.GetGuidStyle(ctx.File.WorkspaceFile);

        Guid randomGuid;
        do
        {
            randomGuid = Guid.NewGuid();
        } while (!ctx.Services.Installation.FindFile(randomGuid).IsNull);

        string guid = ProjectFileType.GuidToString(randomGuid, guidStyle);

        results.Add(new AutoCompleteResult(guid, AutoCompleteResultType.Value, valueNode, in keyContext)
        {
            SortingKey = "0000",
            InlineDescription = "Random GUID"
        });
    }

    IAutoCompleteProvider IAutoCompleteProviderType.AutoCompleteProvider => this;
}