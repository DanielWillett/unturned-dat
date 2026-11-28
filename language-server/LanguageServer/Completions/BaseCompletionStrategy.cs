using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using UnturnedDat.Data;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;

namespace UnturnedDat.LanguageServer.Completions;

internal struct CompletionStrategyContext
{
    public AssetFileType FileType;
    public IParsingServices Services;
    public FilePosition Position;
}

internal abstract class BaseCompletionStrategy
{
    protected static readonly Container<string> CommitKeys = new Container<string>("\t", " ");
    protected static readonly Container<string> FlagCommitKeys = new Container<string>(" ", "\t", "\n");

    public abstract CompletionList GetCompletions(in CompletionStrategyContext context);
}