using UnturnedDat.Data.Files;

namespace UnturnedDat.LanguageServer.Completions;

internal sealed class DecideKeyCompletionStrategyVisitor(FilePosition position) : OrderedNodeVisitor
{
    public BaseCompletionStrategy? Strategy;

    private IParentSourceNode? _lastContainer;

    protected override void AcceptNode(ISourceNode node)
    {
        if (_lastContainer == null)
            return;

        FileRange range = node.Range;
        if (range.End < position)
            return;

        if (range.Start < position)
        {
            switch (node)
            {
                case IPropertySourceNode property:
                    IDictionarySourceNode parent = (IDictionarySourceNode)property.Parent;
                    Strategy = new PropertyKeyCompletionStrategy(parent, property, parent.Count);
                    break;

                case IValueSourceNode value:
                    Strategy = _lastContainer is IDictionarySourceNode d
                                   ? new PropertyValueCompletionStrategy()
                                   : new ListValueCompletionStrategy();
                    break;
            }
        }
        else
        {
            int index = node.Index;
            switch (_lastContainer)
            {
                case IDictionarySourceNode dict:
                    Strategy = new PropertyKeyCompletionStrategy(dict, null, index + 1);
                    break;

                case IListSourceNode list:
                    Strategy = new ListValueCompletionStrategy();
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

        for (IParentSourceNode? parent = node.ParentOrNull; parent != null; parent = parent.ParentOrNull)
        {
            if (parent.Type is not (SourceNodeType.List or SourceNodeType.Dictionary))
                continue;

            _lastContainer = parent;
            break;
        }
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

        for (IParentSourceNode? parent = node.ParentOrNull; parent != null; parent = parent.ParentOrNull)
        {
            if (parent.Type is not (SourceNodeType.List or SourceNodeType.Dictionary))
                continue;

            _lastContainer = parent;
            break;
        }

        if (node.IsRootNode && position >= node.Range.End)
        {
            Strategy = new PropertyKeyCompletionStrategy(node, null, node.Count);
        }
    }
}