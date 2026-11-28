using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text;
using UnturnedDat.Data;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace UnturnedDat.LanguageServer.Completions;

internal sealed class PropertyKeyCompletionStrategy(
    IDictionarySourceNode dictionary,
    IPropertySourceNode? property,
    int insertIndex
) : BaseCompletionStrategy
{
    public override CompletionList GetCompletions(in CompletionStrategyContext context)
    {
        PropertyBreadcrumbs rootBreadcrumbs = PropertyBreadcrumbs.FromNode(dictionary);
        FileEvaluationContext ctx = new FileEvaluationContext(
            context.Services,
            dictionary.File,
            dictionary.GetRootPosition()
        )
        {
            RootBreadcrumbs = rootBreadcrumbs
        };

        if (!ctx.TryGetTargetRoot(out IDictionarySourceNode? root)
            || !rootBreadcrumbs.TryTraceRelativeTo(
                    root,
                    context.FileType.Information,
                    out IAnyValueSourceNode? dictOrValue,
                    out IType? valueType,
                    out DatProperty? property,
                    ref ctx
                )
            || dictOrValue != dictionary
        )
        {
            return new CompletionList();
        }

        List<DatProperty> allProperties = new List<DatProperty>();

        for (DatTypeWithProperties? propType = valueType as DatTypeWithProperties;
             propType != null;
             propType = propType.BaseType
        )
        {
            ImmutableArray<DatProperty> properties = propType.GetPropertyArray(ctx.PropertyContext);
            allProperties.AddRange(properties);
        }

        List<CompletionItem> items = new List<CompletionItem>(allProperties.Count);

        foreach (DatProperty prop in allProperties)
        {
            string key = prop.GetFirstKey(LegacyExpansionFilter.Modern);

            TextEditOrInsertReplaceEdit edit = new TextEditOrInsertReplaceEdit(new TextEdit
            {
                NewText = prop.Key.Any(char.IsWhiteSpace) ? $"\"{key}\"" : key,
                Range = new Range(context.Position.Line - 1, context.Position.Character - 1, context.Position.Line - 1, context.Position.Character - 1)
            });

            prop.Type.TryEvaluateType(out IType? type, ref ctx);

            bool deprecated = prop.Deprecated.GetValueOrDefault<bool>(ref ctx, false).Value;
            string? description = prop.Description.GetValueOrDefault(ref ctx, Optional<string>.Null).Value;
            string? markdown = prop.MarkdownDescription.GetValueOrDefault(ref ctx, Optional<string>.Null).Value;

            CompletionItem completionItem = new CompletionItem
            {
                Label = key,
                SortText = key,
                InsertTextMode = InsertTextMode.AsIs,
                Kind = CompletionItemKind.Property,
                LabelDetails = new CompletionItemLabelDetails
                {
                    Description = description,
                    Detail = type != null ? ": " + type.DisplayName : string.Empty
                },
                Deprecated = deprecated,
                Tags = deprecated ? new Container<CompletionItemTag>(CompletionItemTag.Deprecated) : null,
                Detail = type?.DisplayName,
                Documentation =
                    !string.IsNullOrEmpty(markdown)
                    ? new StringOrMarkupContent(new MarkupContent
                    {
                        Kind = MarkupKind.Markdown,
                        Value = markdown
                    })
                    : !string.IsNullOrEmpty(description) ? new StringOrMarkupContent(description) : null,
                InsertTextFormat = InsertTextFormat.PlainText,
                CommitCharacters = type is FlagType ? FlagCommitKeys : CommitKeys,
                TextEdit = edit
            };

            items.Add(completionItem);
            if (items.Count > 5)
                break;
        }

        return CompletionList.From(items);
    }
}