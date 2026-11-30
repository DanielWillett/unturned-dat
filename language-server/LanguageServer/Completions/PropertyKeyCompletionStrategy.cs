using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Collections.Immutable;
using UnturnedDat.Data;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;
using UnturnedDat.LanguageServer.Files;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace UnturnedDat.LanguageServer.Completions;

internal sealed class PropertyKeyCompletionStrategy(
    IDictionarySourceNode dictionary,
    IPropertySourceNode? property,
    int insertionIndex
) : BaseCompletionStrategy
{
    public override CompletionList GetCompletions(in CompletionStrategyContext context)
    {
        ApplyContext(in context);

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
                    out _,
                    ref ctx
                )
            || dictOrValue != dictionary
        )
        {
            return new CompletionList();
        }

        FileRange propRange = property?.Range ?? default;
        int propLine = propRange.Start.Line;

        ReadOnlyMemory<char> searchStart;
        bool isNewProperty = true;
        if (property != null && propLine == propRange.End.Line && propLine == context.Position.Line)
        {
            isNewProperty = false;
            FilePosition start = propRange.Start;
            int length = Math.Min(property.Key.Length, context.Position.Character - start.Character);
            searchStart = property.KeyIsQuoted
                ? property.Key.AsMemory(0, Math.Min(length, property.Key.Length))
                : property.Key.AsMemory(0, length);
        }
        else
        {
            searchStart = null;
        }

        if (valueType is IAutoCompleteProviderType { AutoCompleteProvider: IDictionaryKeyAutoCompleteProvider dictKeyProvider })
        {
            // handle Dictionary types
            List<AutoCompleteResult> results = new List<AutoCompleteResult>();
            CreateCompletionContext(in context, out AutoCompleteContext keyContext);
            dictKeyProvider.GetDictionaryKeyAutoCompleteCandidates(
                ref ctx,
                results,
                searchStart,
                dictionary,
                property,
                insertionIndex,
                in keyContext
            );

            return CompletionList.From(results.Select(CreateCompletionItem));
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

        ReadOnlySpan<char> searchStartSpan = searchStart.Span;

        foreach (DatProperty prop in allProperties)
        {
            string? key = null;
            // if (!string.IsNullOrEmpty(searchStart))
            // {
                // if (!prop.MatchesKey(searchStart, ref ctx, out DatProperty.KeyMatch keyMatch))
                // {
                //     continue;
                // }
                // 
                // key = keyMatch.GetKey(prop);
            // }
            // else
            // {
                key = prop.GetFirstKey(LegacyExpansionFilter.Modern);
            // }

            if (!searchStartSpan.IsEmpty && !key.AsSpan().StartsWith(searchStartSpan))
            {
                continue;
            }

            TextEditOrInsertReplaceEdit edit;
            string text;
            Range replaceRange;

            // everything must be on one line according to LSP, no reason to do extra work to support multi-line properties
            if (!isNewProperty)
            {
                Range? insertRange = null;
                if (property!.KeyIsQuoted)
                {
                    text = key;
                    replaceRange = new Range(propLine - 1, propRange.Start.Character, propLine - 1, Math.Max(propRange.Start.Character, propRange.End.Character - 1));
                    
                    if (SupportsInsertReplace)
                    {
                        insertRange = new Range(propLine - 1, propRange.Start.Character, propLine - 1, context.Position.Character - 1);
                    }
                }
                else
                {
                    text = key.Any(char.IsWhiteSpace) ? $"\"{key}\"" : key;
                    replaceRange = propRange.ToRange();

                    if (SupportsInsertReplace)
                    {
                        insertRange = new Range(context.Position.Line - 1, propRange.Start.Character - 1, context.Position.Line - 1, context.Position.Character - 1);
                    }
                }

                if (SupportsInsertReplace)
                {
                    edit = new InsertReplaceEdit { NewText = text, Insert = insertRange!, Replace = replaceRange };
                }
                else
                {
                    edit = new TextEdit { NewText = text, Range = replaceRange };
                }
            }
            else
            {
                replaceRange = new Range(context.Position.Line - 1, context.Position.Character - 1, context.Position.Line - 1, context.Position.Character - 1);
                text = key.Any(char.IsWhiteSpace) ? $"\"{key}\"" : key;
                edit = new TextEdit { NewText = text, Range = replaceRange };
            }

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
        }

        return CompletionList.From(items);
    }
}