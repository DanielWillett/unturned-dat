using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;

namespace UnturnedDat.LanguageServer.Completions;

internal sealed class PropertyValueCompletionStrategy(IPropertySourceNode property) : BaseCompletionStrategy
{
    public override CompletionList GetCompletions(in CompletionStrategyContext context)
    {
        ApplyContext(in context);

        if (property.ValueKind != SourceValueType.Value || context.FileType.Information == null)
        {
            // property already has a list or dictionary value, don't provide any options
            return new CompletionList();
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
                    out _,
                    ref ctx
                ))
        {
            return new CompletionList();
        }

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

        if (valueType is DatTypeWithProperties properties)
        {
            if (!properties.TryFindPropertyByKey(property.Key, ref ctx, out DatProperty? datProperty, out _)
                || !datProperty.Type.TryEvaluateType(out IType? propertyType, ref ctx)
                || propertyType is not IAutoCompleteProviderType { AutoCompleteProvider: IValueAutoCompleteProvider valueProvider }
            )
            {
                return new CompletionList();
            }

            List<AutoCompleteResult> results = new List<AutoCompleteResult>();

            valueProvider.GetValueAutoCompleteCandidates(
                ref ctx, results, searchStart, property.Value as IValueSourceNode, property, 0, in keyContext
            );

            return CompletionList.From(results.Select(CreateCompletionItem));
        }
        
        if (valueType is IAutoCompleteProviderType { AutoCompleteProvider: IDictionaryKeyAutoCompleteProvider dictValueProvider })
        {
            List<AutoCompleteResult> results = new List<AutoCompleteResult>();

            dictValueProvider.GetDictionaryValueAutoCompleteCandidates(
                ref ctx, results, searchStart, property, in keyContext
            );

            return CompletionList.From(results.Select(CreateCompletionItem));
        }

        return new CompletionList();
    }
}