using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Collections.Immutable;
using System.Globalization;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Properties;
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
    public override AutoCompletePropertyInfo CalculatePropertyInfo()
    {
        return default;
    }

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
                    out IAnyValueSourceNode? dictionaryOrValue,
                    out IType? valueType,
                    out _,
                    ref ctx
                )
            || dictionaryOrValue is not IDictionarySourceNode dict
        )
        {
            return NoResults;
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

        if (valueType is IAutoCompleteProviderType { AutoCompleteProvider: IDictionaryAutoCompleteProvider dictKeyProvider })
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

        IPropertyOrderFile orderfile = ctx.Services.ProjectFileProvider.GetScaffoldedOrderfile(context.File);

        IFileRelationalModel? model = null;
        if (rootBreadcrumbs.IsRoot)
        {
            model = ctx.Services.RelationalModelProvider.GetProvider(context.File.SourceFile, ctx.PropertyContext);
        }

        (int[] reverseOrder, int altOffset) = orderfile.GetRelativePositions(context.FileType.Type, ctx.PropertyContext);

        Span<int> propertyOrder = new Span<int>(reverseOrder, 0, altOffset);

        scoped CompletionItemState state;
        state.IsNewProperty = isNewProperty;
        state.PropertyLine = propLine;
        state.PropertyRange = propRange;
        state.Context = ref context;
        state.EvalContext = ref ctx;
        state.Items = items;

        for (int i = 0; i < allProperties.Count; i++)
        {
            DatProperty prop = allProperties[i];
            if (prop.Type is NullType)
                continue;

            if (!prop.AssetPosition.IsValidPosition(ctx.RootPosition, ctx.FileHasAssetDictionary, ctx.FileHasMetadataDictionary))
            {
                continue;
            }

            if (model != null)
            {
                if (model.IsDefined(prop))
                {
                    continue;
                }
            }
            else
            {
                // objects don't have many properties this is prob fine
                if (dict.TryResolveProperty(prop, ref ctx, out _, ctx.GetKeyFilter()))
                {
                    continue;
                }
            }

            int order = i < propertyOrder.Length ? propertyOrder[i] : i;

            state.Property = prop;
            state.Order = order;
            
            if (prop.Keys.IsDefaultOrEmpty)
            {
                if (!searchStartSpan.IsEmpty && !prop.Key.AsSpan().StartsWith(searchStartSpan, StringComparison.InvariantCultureIgnoreCase))
                    continue;

                state.Key = prop.Key;
                TryAddCompletionItem(ref state);
                continue;
            }
            
            foreach (DatPropertyKey propKey in prop.Keys)
            {
                if (!ctx.MatchesKeyFilter(propKey.Filter))
                    continue;

                if (!searchStartSpan.IsEmpty && !propKey.Key.AsSpan().StartsWith(searchStartSpan, StringComparison.InvariantCultureIgnoreCase))
                    continue;

                if (propKey.Condition != null &&
                    propKey.Condition.TryEvaluateValue(out Optional<bool> value, ref ctx) && !value.Value)
                    continue;

                state.Key = propKey.Key;
                TryAddCompletionItem(ref state);
            }
        }

        return CompletionList.From(items);
    }

    private ref struct CompletionItemState
    {
        public string Key;
        public DatProperty Property;
        public bool IsNewProperty;
        public int PropertyLine;
        public FileRange PropertyRange;
        public ref readonly CompletionStrategyContext Context;
        public ref FileEvaluationContext EvalContext;
        public List<CompletionItem> Items;
        public int Order;
    }

    private void TryAddCompletionItem(ref CompletionItemState s)
    {
        TextEditOrInsertReplaceEdit edit;
        string text;
        Range replaceRange;

        // everything must be on one line according to LSP, no reason to do extra work to support multi-line properties
        if (!s.IsNewProperty)
        {
            Range? insertRange = null;
            if (property!.KeyIsQuoted)
            {
                text = s.Key;
                replaceRange = new Range(s.PropertyLine - 1, s.PropertyRange.Start.Character, s.PropertyLine - 1, Math.Max(s.PropertyRange.Start.Character, s.PropertyRange.End.Character - 1));

                if (SupportsInsertReplace)
                {
                    insertRange = new Range(s.PropertyLine - 1, s.PropertyRange.Start.Character, s.PropertyLine - 1, s.Context.Position.Character - 1);
                }
            }
            else
            {
                text = StringHelper.CreateQuotedDatValueIfNeeded(s.Key, isKey: true);
                replaceRange = s.PropertyRange.ToRange();

                if (SupportsInsertReplace)
                {
                    insertRange = new Range(s.Context.Position.Line - 1, s.PropertyRange.Start.Character - 1, s.Context.Position.Line - 1, s.Context.Position.Character - 1);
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
            replaceRange = new Range(s.Context.Position.Line - 1, s.Context.Position.Character - 1, s.Context.Position.Line - 1, s.Context.Position.Character - 1);
            text = StringHelper.CreateQuotedDatValueIfNeeded(s.Key, isKey: true);
            edit = new TextEdit { NewText = text, Range = replaceRange };
        }

        s.Property.Type.TryEvaluateType(out IType? type, ref s.EvalContext);

        bool deprecated = s.Property.Deprecated.GetValueOrDefault<bool>(ref s.EvalContext, false).Value;
        string? description = s.Property.Description.GetValueOrDefault(ref s.EvalContext, Optional<string>.Null).Value;
        string? markdown = s.Property.MarkdownDescription.GetValueOrDefault(ref s.EvalContext, Optional<string>.Null).Value;
        /*
         * order:
         *  which should come after the current property
         *  
         *
         */

        CompletionItem completionItem = new CompletionItem
        {
            Label = s.Key,
            SortText = s.Order.ToString("D4", CultureInfo.InvariantCulture),
            InsertTextMode = InsertTextMode.AsIs,
            Kind = CompletionItemKind.Property,
            LabelDetails = new CompletionItemLabelDetails
            {
                Description = type?.DisplayName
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

        s.Items.Add(completionItem);
    }
}