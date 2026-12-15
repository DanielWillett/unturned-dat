using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Globalization;
using UnturnedDat.Data;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.LanguageServer.Completions;

internal sealed class PropertyValueCompletionStrategy(IPropertySourceNode property) : BaseCompletionStrategy
{
    private AutoCompletePropertyInfo _info;
    
    public override AutoCompletePropertyInfo CalculatePropertyInfo()
    {
        return _info;
    }

    public override CompletionList GetCompletions(in CompletionStrategyContext context)
    {
        ApplyContext(in context);

        if (property.ValueKind != SourceValueType.Value || context.FileType.Information == null)
        {
            // property already has a list or dictionary value, don't provide any options
            return NoResults;
        }

        PropertyBreadcrumbs rootBreadcrumbs = PropertyBreadcrumbs.FromNode(property);
        FileEvaluationContext ctx = new FileEvaluationContext(
            context.Services,
            property.File,
            property.GetRootPosition()
        )
        {
            RootBreadcrumbs = rootBreadcrumbs
        };

        if (!ctx.TryGetTargetRoot(out IDictionarySourceNode? root)
            || !rootBreadcrumbs.TryTraceRelativeTo(
                root,
                context.FileType.Information,
                out _,
                out IType? valueType,
                out DatProperty? datProperty,
                ref ctx
            ))
        {
            return NoResults;
        }

        _info = new AutoCompletePropertyInfo { Property = datProperty, Type = valueType };

        ReadOnlyMemory<char> searchStart;
        if (property.Value is IValueSourceNode valueNode)
        {
            string val = valueNode.Value;
            FilePosition start = valueNode.Range.Start;

            int length = Math.Min(val.Length, context.Position.Character - start.Character);
            searchStart = valueNode.IsQuoted
                ? val.AsMemory(0, Math.Min(length, val.Length))
                : val.AsMemory(0, length);
        }
        else
        {
            searchStart = ReadOnlyMemory<char>.Empty;
        }

        CreateCompletionContext(in context, out AutoCompleteContext keyContext);

        if (searchStart.IsEmpty && valueType is UInt16Type && datProperty?.Key == "ID" && datProperty.Owner.TypeName.Equals(QualifiedType.AssetBaseType))
        {
            return GetIdPropertyCompletions(ref ctx, in context, in keyContext);
        }

        if (valueType is DatTypeWithProperties properties)
        {
            if (!properties.TryFindPropertyByKey(property.Key, ref ctx, out DatProperty? datProperty2, out _)
                || !datProperty2.Type.TryEvaluateType(out IType? propertyType, ref ctx))
            {
                return NoResults;
            }

            if (searchStart.IsEmpty && propertyType is UInt16Type && datProperty2.Key == "ID" && datProperty2.Owner.TypeName.Equals(QualifiedType.AssetBaseType))
            {
                return GetIdPropertyCompletions(ref ctx, in context, in keyContext);
            }

            if (propertyType is not IAutoCompleteProviderType { AutoCompleteProvider: IValueAutoCompleteProvider valueProvider })
            {
                return NoResults;
            }

            List<AutoCompleteResult> results = new List<AutoCompleteResult>();

            valueProvider.GetValueAutoCompleteCandidates(
                ref ctx, results, searchStart, property.Value as IValueSourceNode, property, 0, in keyContext
            );

            return CompletionList.From(results.Select(CreateCompletionItem));
        }
        
        if (valueType is IAutoCompleteProviderType { AutoCompleteProvider: IDictionaryAutoCompleteProvider dictValueProvider })
        {
            List<AutoCompleteResult> results = new List<AutoCompleteResult>();

            dictValueProvider.GetDictionaryValueAutoCompleteCandidates(
                ref ctx, results, searchStart, property, in keyContext
            );

            return CompletionList.From(results.Select(CreateCompletionItem));
        }

        return NoResults;
    }

    private CompletionList GetIdPropertyCompletions(ref FileEvaluationContext ctx, in CompletionStrategyContext context, in AutoCompleteContext keyContext)
    {
        // ID property
        QualifiedType type = context.File.SourceFile.ActualType;
        int category = ctx.Services.Database.Information.GetAssetCategory(type, OneOrMore<QualifiedType>.Null);
        if (category > 0)
        {
            AssetCategoryValue c = new AssetCategoryValue(category);
            ushort? baseId = context.Services.ProjectFileProvider.GetBaseId(context.File, c);

            if (baseId.HasValue)
            {
                ushort? id = context.Services.Installation.FindOpenId(baseId.Value, c, context.Services.Workspace, ignoreFile: context.File);
                if (id.HasValue)
                {
                    return CompletionList.From(CreateCompletionItem(
                        new AutoCompleteResult(
                            id.Value.ToString(CultureInfo.InvariantCulture),
                            AutoCompleteResultType.Value,
                            property.Value,
                            in keyContext
                        )
                        {
                            SortingKey = "0000",
                            InlineDescription = $"Unused {c.Casing} ID"
                        }));
                }

                return CompletionList.From(CreateCompletionItem(new AutoCompleteResult(string.Empty, AutoCompleteResultType.Value, property.Value, in keyContext)
                {
                    SortingKey = "0000",
                    UnformattedLabel = "No open IDs available"
                }));
            }

            return CompletionList.From(CreateCompletionItem(new AutoCompleteResult(string.Empty, AutoCompleteResultType.Value, property.Value, in keyContext)
            {
                SortingKey = "0000",
                UnformattedLabel = "Configure \"Base_IDs\" to use auto-complete"
            }));
        }

        return NoResults;
    }
}