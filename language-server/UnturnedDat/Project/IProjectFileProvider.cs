using System;
using System.Collections.Generic;
using UnturnedDat.Data.Spec;

namespace UnturnedDat.Data.Project;

/// <summary>
/// Provides access to all active project files given the context of a file.
/// </summary>
public interface IProjectFileProvider
{
    /// <summary>
    /// Enumerates project files in hierarchical order (with the most precise one first).
    /// </summary>
    IEnumerable<ProjectFile> EnumerateProjectFiles(IWorkspaceFile? fileContext);

    /// <summary>
    /// Gets a merged orderfile that applies to the given file.
    /// </summary>
    IPropertyOrderFile GetScaffoldedOrderfile(IWorkspaceFile? fileContext);

    /// <summary>
    /// Enumerates project files in hierarchical order (with the most precise one first), choosing the first non-null value.
    /// </summary>
    T? AggregateProjectFiles<T>(IWorkspaceFile? fileContext, Func<ProjectFile, T> selector) where T : class?;

    /// <summary>
    /// Enumerates project files in hierarchical order (with the most precise one first), choosing the first non-null value.
    /// </summary>
    T? AggregateProjectFiles<T>(IWorkspaceFile? fileContext, Func<ProjectFile, T?> selector) where T : struct;
}

/// <summary>
/// Implementation of <see cref="IProjectFileProvider"/> that has no project files and exclusively uses the global orderfile.
/// </summary>
public sealed class NilProjectFileProvider : IProjectFileProvider
{
    private readonly IAssetSpecDatabase _database;

    public NilProjectFileProvider(IAssetSpecDatabase database)
    {
        _database = database;
    }

    /// <inheritdoc />
    public IEnumerable<ProjectFile> EnumerateProjectFiles(IWorkspaceFile? fileContext) => Array.Empty<ProjectFile>();

    /// <inheritdoc />
    public IPropertyOrderFile GetScaffoldedOrderfile(IWorkspaceFile? fileContext)
    {
        return _database.GlobalOrderFile;
    }

    /// <inheritdoc />
    public T? AggregateProjectFiles<T>(IWorkspaceFile? fileContext, Func<ProjectFile, T> selector)
        where T : class?
    {
        return null;
    }

    /// <inheritdoc />
    public T? AggregateProjectFiles<T>(IWorkspaceFile? fileContext, Func<ProjectFile, T?> selector)
        where T : struct
    {
        return null;
    }
}

/// <summary>
/// Extensions for <see cref="IProjectFileProvider"/>.
/// </summary>
public static class ProjectFileProviderExtensions
{
    extension(IProjectFileProvider provider)
    {
        /// <summary>
        /// Gets the current GUID style given all project files.
        /// </summary>
        public GuidStyle GetGuidStyle(IWorkspaceFile? fileContext)
        {
            return provider.AggregateProjectFiles(fileContext, p => p.GuidStyle) ?? GuidStyle.NormalLower;
        }
        
        /// <summary>
        /// Gets the preferred language given all project files.
        /// </summary>
        public string GetPreferredLanguage(IWorkspaceFile? fileContext)
        {
            return provider.AggregateProjectFiles(fileContext, p => p.PreferredLanguage) ?? "English";
        }

        /// <summary>
        /// Gets the configured base ID for the given category.
        /// </summary>
        public ushort? GetBaseId(IWorkspaceFile? fileContext, AssetCategoryValue category)
        {
            if (category == AssetCategoryValue.None)
            {
                return null;
            }

            int index = category.Index;
            return provider.AggregateProjectFiles(fileContext, p => !p.BaseIds.IsDefault && index - 1 < p.BaseIds.Length ? p.BaseIds[index - 1] : null);
        }

        /// <summary>
        /// Gets the current keyword casing setting given all project files.
        /// </summary>
        public KeywordCasingStyle GetKeywordCasing(IWorkspaceFile? fileContext)
        {
            return provider.AggregateProjectFiles(fileContext, p => p.KeywordCasingStyle) ?? KeywordCasingStyle.LowerCase;
        }
    }
}