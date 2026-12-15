using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using UnturnedDat.Data;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.LanguageServer.Files;

namespace UnturnedDat.LanguageServer.Completions;

internal struct CompletionStrategyContext
{
    public AssetFileType FileType;
    public IParsingServices Services;
    public FilePosition Position;
    public OpenedFile File;
    public ClientCapabilities? Capabilities;
    public CompletionContext? Context;
    public Lazy<AutoCompletePropertyInfo> PropertyInfo;
}

internal abstract class BaseCompletionStrategy
{
    protected static readonly Container<string> CommitKeys = new Container<string>("\t", " ", "\"");
    protected static readonly Container<string> FlagCommitKeys = new Container<string>(" ", "\t", "\n", "\"");
    protected static readonly Container<string> ValueCommitKeys = new Container<string>("\t", "\n", "\"");
    protected static readonly Container<string> CommaDelimitedCommitKeys = new Container<string>(",", "\t", "\n", "\"");

    protected bool SupportsInsertReplace;
    protected bool SupportsCommitChars;

    protected static readonly CompletionList NoResults = new CompletionList();

    public abstract CompletionList GetCompletions(in CompletionStrategyContext context);
    public abstract AutoCompletePropertyInfo CalculatePropertyInfo();

    protected void ApplyContext(in CompletionStrategyContext context)
    {
        SupportsInsertReplace = context.Capabilities?.TextDocument?.Completion.Value?.CompletionItem?.InsertReplaceSupport is true;
        SupportsCommitChars = context.Capabilities?.TextDocument?.Completion.Value?.CompletionItem?.CommitCharactersSupport is true;
    }

    protected void CreateCompletionContext(in CompletionStrategyContext context, out AutoCompleteContext keyContext)
    {
        if (context.Context is { TriggerCharacter: { Length: 1 } trigger, TriggerKind: CompletionTriggerKind.TriggerCharacter })
            keyContext.TriggerKey = trigger[0];
        else
            keyContext.TriggerKey = '\0';

        keyContext.CaretPosition = context.Position;
        keyContext.Property = context.PropertyInfo;
    }

    protected virtual CompletionItem CreateCompletionItem(AutoCompleteResult result)
    {
        CompletionItemKind itemKind = result.Type switch
        {
            AutoCompleteResultType.Key or AutoCompleteResultType.FlagKey => CompletionItemKind.Property,
            _ => CompletionItemKind.Constant
        };

        AutoCompleteFlags flags = result.Flags;

        if (result.ValueType != null)
        {
            SymbolKind symbolKind = (flags & AutoCompleteFlags.Keyword) != 0 ? SymbolKind.Key : result.ValueType.GetSymbolKind();
            itemKind = symbolKind.ToCompletionItemKind();
        }

        string? searchString = result.SearchKey;
        if ((flags & AutoCompleteFlags.AppendQuoteToSearchString) != 0)
        {
            searchString = searchString == null ? $"{result.Text}\"" : $"{searchString}\"";
        }

        return new CompletionItem
        {
            Label = result.UnformattedLabel ?? result.Text,
            CommitCharacters = !SupportsCommitChars ? null : result.Type switch
            {
                AutoCompleteResultType.FlagKey             => FlagCommitKeys,
                AutoCompleteResultType.Key                 => CommitKeys,
                AutoCompleteResultType.CommaDelimitedValue => CommaDelimitedCommitKeys,
                _                                          => ValueCommitKeys
            },
            TextEdit =
                SupportsInsertReplace && result.InsertRange != result.ReplaceRange
                  ? new InsertReplaceEdit
                    {
                        Insert = result.InsertRange.ToRange(),
                        Replace = result.ReplaceRange.ToRange(),
                        NewText = result.Text
                    }
                  : new TextEdit
                    {
                        Range = result.InsertRange.ToRange(),
                        NewText = result.Text
                    },
            Kind = itemKind,
            Deprecated = (flags & AutoCompleteFlags.Deprecated) != 0,
            Tags = (flags & AutoCompleteFlags.Deprecated) != 0 ? Container.From(CompletionItemTag.Deprecated) : null,
            Documentation = string.IsNullOrEmpty(result.Description) ? null : result.DescriptionIsMarkdown
                                ? new MarkupContent { Value = result.Description, Kind = MarkupKind.Markdown }
                                : result.Description,
            SortText = result.SortingKey ?? result.UnformattedLabel,
            FilterText = searchString,
            Detail = result.ValueType?.DisplayName,
            LabelDetails = string.IsNullOrEmpty(result.InlineDescription) ? null : new CompletionItemLabelDetails
            {
                Description = result.InlineDescription
            },
            Preselect = (flags & AutoCompleteFlags.Preselected) != 0
        };
    }
}