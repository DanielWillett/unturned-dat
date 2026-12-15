using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Types;

[DebuggerDisplay("{Text}")]
public sealed class AutoCompleteResult
{
    private readonly bool _isQuoted;
    public required string Text { get; set; }
    public required FileRange InsertRange { get; init; }
    public required FileRange ReplaceRange { get; init; }
    public required AutoCompleteResultType Type { get; set; }

    public AutoCompleteFlags Flags
    {
        get => field | (_isQuoted ? AutoCompleteFlags.AppendQuoteToSearchString : 0);
        set;
    }

    public IType? ValueType { get; set; }
    public string? UnformattedLabel { get; set; }
    public string? Description { get; set; }
    public bool DescriptionIsMarkdown { get; set; }

    public string? InlineDescription { get; set; }
    public IValue? Value { get; set; }

    public string? SortingKey { get; set; }
    public string? SearchKey { get; set; }

    public AutoCompleteResult() { }

    /// <summary>
    /// Create an auto-complete result that replaces the value of a node, or inserts new text if no node is given.
    /// </summary>
    [SetsRequiredMembers]
    public AutoCompleteResult(
        string text,
        AutoCompleteResultType type,
        ISourceNode? node,
        in AutoCompleteContext context
    )
    {
        bool isQuoted = node switch
        {
            IPropertySourceNode prop => prop.KeyIsQuoted,
            IValueSourceNode v       => v.IsQuoted,
            _                        => false
        };

        Text = text;
        if (!isQuoted
            && StringHelper.DoesDatValueNeedQuotes(text, type is AutoCompleteResultType.Key or AutoCompleteResultType.FlagKey)
        )
        {
            Text = StringHelper.CreateQuotedDatValue(text);
            UnformattedLabel = text.Length == 0 ? "<empty>" : text;
        }

        Type = type;
        FileRange parentRange;
        if (node != null)
        {
            parentRange = node.Range;
            if (parentRange.Start.Line != parentRange.End.Line)
                node = null;
        }
        else
        {
            Unsafe.SkipInit(out parentRange);
        }

        ref readonly FilePosition caretPosition = ref context.CaretPosition;

        if (node != null)
        {
            int line = parentRange.Start.Line;
            if (isQuoted)
            {
                ReplaceRange = new FileRange(line, parentRange.Start.Character + 1, line, Math.Max(parentRange.Start.Character, parentRange.End.Character - 1));
                InsertRange = new FileRange(line, parentRange.Start.Character + 1, line, Math.Min(caretPosition.Character - 1, parentRange.End.Character - 1));
            }
            else
            {
                ReplaceRange = parentRange;
                InsertRange = new FileRange(caretPosition.Line, parentRange.Start.Character, caretPosition.Line, caretPosition.Character - 1);
            }
        }
        else
        {
            ReplaceRange = new FileRange(caretPosition.Line, caretPosition.Character, caretPosition.Line, caretPosition.Character - 1);
            InsertRange = ReplaceRange;
        }

        _isQuoted = isQuoted;
    }
}

public enum AutoCompleteResultType
{
    Value,
    Key,
    FlagKey,
    CommaDelimitedValue
}

[Flags]
public enum AutoCompleteFlags
{
    None,
    Experimental = 1,
    Deprecated = 2,
    Keyword = 4,
    Preselected = 8,
    AppendQuoteToSearchString = 16
}