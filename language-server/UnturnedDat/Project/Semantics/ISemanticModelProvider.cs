using System;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Properties;

namespace UnturnedDat.Data.Project.Semantics;

/// <summary>
/// Provides semantic models for source files, usually caching them and only re-calculating them when needed.
/// </summary>
public interface ISemanticModelProvider
{
    /// <summary>
    /// Gets or creates an updated semantic model for a file.
    /// </summary>
    FileModel GetSemanticModel(ISourceFile file, SpecPropertyContext context, SemanticModelOptions options = SemanticModelOptions.Default);

    /// <summary>
    /// Gets an updated semantic model for a file if it's already been created elsewhere, otherwise returns <see langword="false"/>.
    /// </summary>
    bool TryGetSemanticModel(
        ISourceFile file,
        SpecPropertyContext context,
        [NotNullWhen(true)] out FileModel? model,
        SemanticModelOptions options = SemanticModelOptions.Default
    );

    /// <summary>
    /// If needed, removes the given file from any caches.
    /// </summary>
    void RemoveSemanticModelFromCache(string filePath);
}

/// <summary>
/// Options passed to <see cref="ISemanticModelProvider"/> to fetch semantic models.
/// </summary>
[Flags]
public enum SemanticModelOptions
{
    /// <summary>
    /// No special behavior.
    /// </summary>
    None,
    
    /// <summary>
    /// Ensure diagnostics have been collected.
    /// </summary>
    WithDiagnostics = 1,

    /// <summary>
    /// The default options.
    /// </summary>
    Default = None
}

/// <summary>
/// Extensions for implementations of <see cref="ISemanticModelProvider"/>.
/// </summary>
public static class SemanticModelProviderExtensions
{
    extension(ISemanticModelProvider provider)
    {
        /// <inheritdoc cref="ISemanticModelProvider.GetSemanticModel"/>
        public FileModel GetSemanticModel(ISourceFile file, SemanticModelOptions options = SemanticModelOptions.Default)
        {
            SpecPropertyContext context = file is ILocalizationSourceFile
                                              ? SpecPropertyContext.Localization
                                              : SpecPropertyContext.Property;

            return provider.GetSemanticModel(file, context, options);
        }

        /// <inheritdoc cref="ISemanticModelProvider.TryGetSemanticModel"/>
        public bool TryGetSemanticModel(
            ISourceFile file,
            [NotNullWhen(true)] out FileModel? model,
            SemanticModelOptions options = SemanticModelOptions.Default
        )
        {
            SpecPropertyContext context = file is ILocalizationSourceFile
                                              ? SpecPropertyContext.Localization
                                              : SpecPropertyContext.Property;

            return provider.TryGetSemanticModel(file, context, out model, options);
        }
    }
}