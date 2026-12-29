using System.Text.Json;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Types;

/// <summary>
/// The unique ID of an NPC spawnpoint node as set in the level editor.
/// <para>Example: <c>Asset.NPCVehicleReward.Spawnpoint</c></para>
/// <code>
/// Prop liberator_spawn_jet
/// </code>
/// </summary>
public sealed class SpawnpointIdType : PrimitiveType<string, SpawnpointIdType>, ITypeParser<string>
{
    public const string TypeId = "SpawnpointId";

    public override string Id => TypeId;

    public override string DisplayName => Properties.Resources.Type_Name_SpawnpointId;

    public override ITypeParser<string> Parser => this;

    public override int GetHashCode() => 839766959;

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
        
        if (args.DiagnosticSink == null || !ctx.TryGetRelevantMap(out _))
        {
            return true;
        }

        // todo check if spawnpoint ID exists.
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