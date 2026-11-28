using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System;
using System.Collections.Generic;
using System.Text;

namespace UnturnedDat.LanguageServer.Completions;

internal sealed class ListValueCompletionStrategy : BaseValueCompletionStrategy
{
    public override CompletionList GetCompletions(in CompletionStrategyContext context)
    {
        throw new NotImplementedException();
    }
}

internal sealed class PropertyValueCompletionStrategy : BaseValueCompletionStrategy
{
    public override CompletionList GetCompletions(in CompletionStrategyContext context)
    {
        throw new NotImplementedException();
    }
}

internal abstract class BaseValueCompletionStrategy : BaseCompletionStrategy
{
    
}
