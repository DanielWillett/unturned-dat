using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;

namespace UnturnedDat.LanguageServer.Completions;

internal sealed class ListValueCompletionStrategy(
    IListSourceNode listNode,
    IValueSourceNode? valueNode,
    int insertionIndex
) : BaseCompletionStrategy
{
    private AutoCompletePropertyInfo _info;

    public override AutoCompletePropertyInfo CalculatePropertyInfo()
    {
        return _info;
    }

    public override CompletionList GetCompletions(in CompletionStrategyContext context)
    {
        ApplyContext(in context);

        PropertyBreadcrumbs rootBreadcrumbs = PropertyBreadcrumbs.FromNode(listNode);
        FileEvaluationContext ctx = new FileEvaluationContext(
            context.Services,
            listNode.File,
            listNode.GetRootPosition()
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
                )
            || valueType is not IAutoCompleteProviderType { AutoCompleteProvider: IListValueAutoCompleteProvider listValueProvider })
        {
            return NoResults;
        }

        _info = new AutoCompletePropertyInfo { Property = datProperty, Type = valueType };

        ReadOnlyMemory<char> searchStart;
        if (valueNode != null)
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

        List<AutoCompleteResult> results = new List<AutoCompleteResult>();
        CreateCompletionContext(in context, out AutoCompleteContext keyContext);
        listValueProvider.GetListValueAutoCompleteCandidates(ref ctx, results, searchStart, listNode, valueNode, insertionIndex, in keyContext);

        return CompletionList.From(results.Select(CreateCompletionItem));
    }
}