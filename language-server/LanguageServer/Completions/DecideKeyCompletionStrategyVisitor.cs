using UnturnedDat.Data.Files;

namespace UnturnedDat.LanguageServer.Completions;

internal sealed class DecideKeyCompletionStrategyVisitor(FilePosition position) : OrderedNodeVisitor
{
    public BaseCompletionStrategy? Strategy;

    private IParentSourceNode? _lastContainer;

    protected override bool IgnoreMetadata => false;
    protected override void AcceptCommentOnly(ICommentSourceNode node)
    {
        FileRange range = node.Range;
        range = new FileRange(range.Start.Line, range.Start.Character, range.End.Line, range.End.Character + 1);
        if (range.Start > position || range.End < position)
            return;

        Strategy = null;
        throw new BreakException();
    }

    protected override void AcceptWhiteSpace(IWhiteSpaceSourceNode node)
    {
        if (_lastContainer == null)
            return;

        FileRange range = node.Range;
        range = new FileRange(range.Start.Line, range.Start.Character, range.End.Line, range.End.Character + 1);
        if (range.Start > position || range.End < position)
            return;

        switch (_lastContainer)
        {
            case IDictionarySourceNode dict:
                Strategy = new PropertyKeyCompletionStrategy(dict, null, node.ChildIndex);
                throw new BreakException();

            case IListSourceNode list:
                Strategy = new ListValueCompletionStrategy(list, null, node.ChildIndex);
                throw new BreakException();
        }
    }

    protected override void AcceptNode(ISourceNode node)
    {
        if (_lastContainer == null)
            return;

        IPropertySourceNode? propertyNode = node as IPropertySourceNode;

        // extend range by 1 char so it matches the end of the node
        FileRange range = node.Range;
        range = new FileRange(range.Start.Line, range.Start.Character, range.End.Line, range.End.Character + 1);

        if (range.End < position)
        {
            if (propertyNode is { HasValue: false } && range.Start.Line == position.Line)
            {
                Strategy = new PropertyValueCompletionStrategy(propertyNode);
                throw new BreakException();
            }
            return;
        }

        if (range.Start <= position)
        {
            switch (node)
            {
                case IPropertySourceNode property:
                    IDictionarySourceNode parent = (IDictionarySourceNode)property.Parent;
                    Strategy = new PropertyKeyCompletionStrategy(parent, property, parent.Count);
                    break;

                case IValueSourceNode value:
                    Strategy = _lastContainer switch
                    {
                        IDictionarySourceNode => new PropertyValueCompletionStrategy((IPropertySourceNode)value.Parent),
                        IListSourceNode l => new ListValueCompletionStrategy(l, value, value.ChildIndex),
                        _ => null // shouldn't really happen
                    };
                    break;
            }
        }
        else
        {
            int index = node.ChildIndex;
            switch (_lastContainer)
            {
                case IDictionarySourceNode dict:
                    Strategy = new PropertyKeyCompletionStrategy(dict, null, index);
                    break;

                case IListSourceNode list:
                    Strategy = new ListValueCompletionStrategy(list, null, index);
                    break;
            }
        }

        throw new BreakException();
    }

    protected override void AcceptList(IListSourceNode node)
    {
        if (!node.Range.Contains(position))
        {
            base.AcceptList(node);
            return;
        }

        _lastContainer = node;
    }

    protected override void AcceptEndList(IListSourceNode node)
    {
        if (_lastContainer != node)
            return;

        Strategy = new ListValueCompletionStrategy(node, null, node.Count);
        throw new BreakException();
    }

    protected override void AcceptDictionary(IDictionarySourceNode node)
    {
        if (!node.IsRootNode && !node.Range.Contains(position))
        {
            base.AcceptDictionary(node);
            return;
        }

        _lastContainer = node;
    }

    protected override void AcceptEndDictionary(IDictionarySourceNode node)
    {
        if (_lastContainer != node)
            return;

        Strategy = new PropertyKeyCompletionStrategy(node, null, node.Count);
        throw new BreakException();
    }
}