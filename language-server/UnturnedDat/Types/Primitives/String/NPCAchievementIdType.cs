using System.Collections.Generic;
using System.Text.Json;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Types;

/// <summary>
/// The name of an NPC achievement. Valid NPC achievements are listed in the Status.json file under "Achievements"."NPC_Achievement_IDs".
/// <para>Example: <c>Asset.NPCAchievementReward.ID</c></para>
/// <code>
/// Prop Soulcrystal
/// </code>
/// </summary>
public sealed class NPCAchievementIdType : PrimitiveType<string, NPCAchievementIdType>, ITypeParser<string>
{
    public const string TypeId = "NPCAchievementId";

    public override string Id => TypeId;

    public override string DisplayName => Properties.Resources.Type_Name_NPCAchievementId;

    public override ITypeParser<string> Parser => this;

    public override int GetHashCode() => 2031038088;

    /// <inheritdoc />
    public bool TryParse(ref TypeParserArgs<string> args, ref FileEvaluationContext ctx, out Optional<string> value)
    {
        if (TypeParsers.TryApplyMissingValueBehavior(ref args, ref ctx, out value, out bool rtn))
        {
            return rtn;
        }

        if (!TypeParsers.String.TryParse(ref args, ref ctx, out value))
        {
            args.Result = TypeParserResult.Failed;
            return false;
        }

        args.Result = TypeParserResult.Successful;
        if (args.DiagnosticSink == null || !value.HasValue)
            return true;

        // NPCAchievementIds usually implemented with ImmutableHashSet
        ICollection<string>? achIds = ctx.Services.Database.NPCAchievementIds;
        if (achIds == null || !achIds.Contains(value.Value))
        {
            args.DiagnosticSink?.UNT1013(ref args, value.Value);
        }

        return true;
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
}