using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Project.Semantics;

/// <summary>
/// Default implementation of <see cref="ISemanticModelProvider"/> which provides semantic models and caches them by file path and context.
/// </summary>
public sealed class SemanticModelProvider : ISemanticModelProvider
{
    private readonly Lazy<IParsingServices> _services;
    private readonly ConcurrentDictionary<FileKey, FileModel> _models = new ConcurrentDictionary<FileKey, FileModel>();

    public SemanticModelProvider(IParsingServices services)
    {
        _services = LazyUtil.CreatePredefinedInstance(services);
    }

    public SemanticModelProvider(Lazy<IParsingServices> services)
    {
        _services = services;
    }

    /// <inheritdoc />
    public FileModel GetSemanticModel(ISourceFile file, SpecPropertyContext context, SemanticModelOptions options = SemanticModelOptions.Default)
    {
        FileKey k;
        k.FilePath = file.WorkspaceFile.File;
        k.IsLocalization = context is SpecPropertyContext.Localization or SpecPropertyContext.CrossReferenceLocalization;

#if NETCOREAPP2_0_OR_GREATER || NETSTANDARD2_1_OR_GREATER || NET472_OR_GREATER
        GetOrAddState state;
        state.File = file;
        state.Services = _services.Value;

        FileModel model = _models.GetOrAdd(k, static (k, state) => new FileModel(state.File, k.IsLocalization ? SpecPropertyContext.Localization : SpecPropertyContext.Property, state.Services), state);
#else
        FileModel model = _models.GetOrAdd(k, _ => new FileModel(file, context, _services.Value));
#endif
        UpdateModel(model, file, options);
        return model;
    }

#if NETCOREAPP2_0_OR_GREATER || NETSTANDARD2_1_OR_GREATER || NET472_OR_GREATER
    private struct GetOrAddState
    {
        public IParsingServices Services;
        public ISourceFile File;
    }
#endif

    /// <inheritdoc />
    public bool TryGetSemanticModel(
        ISourceFile file,
        SpecPropertyContext context,
        [NotNullWhen(true)] out FileModel? model,
        SemanticModelOptions options = SemanticModelOptions.Default)
    {
        FileKey k;
        k.FilePath = file.WorkspaceFile.File;
        k.IsLocalization = context is SpecPropertyContext.Localization or SpecPropertyContext.CrossReferenceLocalization;

        if (!_models.TryGetValue(k, out FileModel? m))
        {
            model = null;
            return false;
        }

        UpdateModel(m, file, options);
        model = m;
        return true;
    }

    private static void UpdateModel(FileModel model, ISourceFile file, SemanticModelOptions options)
    {
        bool force = false;
        if ((options & SemanticModelOptions.WithDiagnostics) != 0 && !model.CollectDiagnostics)
        {
            force = true;
            model.CollectDiagnostics = true;
        }

        model.Rebuild(file, force);
    }

    /// <inheritdoc />
    public void RemoveSemanticModelFromCache(string filePath)
    {
        FileKey k;
        k.FilePath = filePath;
        k.IsLocalization = false;
        _models.TryRemove(k, out _);
        k.IsLocalization = true;
        _models.TryRemove(k, out _);
    }

    private struct FileKey : IEquatable<FileKey>
    {
        public string FilePath;
        public bool IsLocalization;

        public bool Equals(FileKey other)
        {
            return IsLocalization == other.IsLocalization && string.Equals(FilePath, other.FilePath, OSPathHelper.PathComparison);
        }

        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            return obj is FileKey k && Equals(k);
        }

        public override int GetHashCode()
        {
            int hash = OSPathHelper.PathComparer.GetHashCode(FilePath);
            return IsLocalization ? ~hash : hash;
        }
    }
}