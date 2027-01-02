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
/// References a valid action key for blueprint actions which are loaded from the <c>Localization\English\Player\PlayerDashboardInventory.dat</c> file.
/// <para>Example: <c>ItemAsset.Action.CommonTextId</c></para>
/// <code>
/// Prop Store
/// </code>
/// </summary>
/// <remarks>Any lines ending in <c>_Button</c> and <c>_Button_Tooltip</c> are valid.</remarks>
public sealed class ActionKeyType : PrimitiveType<string, ActionKeyType>, ITypeParser<string>, IValueMetadataProviderType<string>
{
    public const string TypeId = "ActionKey";

    public override string Id => TypeId;

    public override string DisplayName => Properties.Resources.Type_Name_ActionKey;

    public override ITypeParser<string> Parser => this;

    public override int GetHashCode() => 1338896614;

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

        // ActionKeys usually implemented with ImmutableHashSet
        IDictionary<string, ActionButton>? achIds = ctx.Services.Database.ValidActionButtons;
        if (achIds == null || !achIds.ContainsKey(value.Value))
        {
            args.DiagnosticSink?.UNT1014(ref args, value.Value);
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

    /// <inheritdoc />
    public bool PopulateMetadata(
        IAnyValueSourceNode? node,
        ref FileEvaluationContext ctx,
        ValueMetadata<string> metadata,
        ValueMetadataIncludes includes)
    {
        if (!metadata.Value.HasValue
            || ctx.Services.Database.ValidActionButtons == null
            || !ctx.Services.Database.ValidActionButtons.TryGetValue(metadata.Value.Value, out ActionButton buttonInfo))
        {
            return false;
        }

        if ((includes & ValueMetadataIncludes.Details) != 0)
        {
            metadata.DisplayName = buttonInfo.ButtonValue;
            metadata.Description = buttonInfo.TooltipValue;
            metadata.Variable = buttonInfo.Key;
        }
        return true;
    }
}