using System;
using System.Collections.Immutable;
using System.Linq;
using AssetsTools.NET.Extra;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Files;

public static class SourceFileExtensions
{
    extension(IAssetSourceFile file)
    {
        /// <summary>
        /// Gets the localization file for the given language, falling back to English, then to the first available localization file.
        /// </summary>
        /// <param name="preferredLanguage">The language to prioritize, defaulting to 'English'. If this parameter is overridden and the language isn't available, it will fall back to English.</param>
        /// <returns>The first localization file available, or <see langword="null"/> if there are no localization files for this asset.</returns>
        public ILocalizationSourceFile? GetDefaultLocalizationFile(IParsingServices services)
        {
            string preferredLanguage = services.ProjectFileProvider.GetPreferredLanguage(file.WorkspaceFile);

            ImmutableArray<ILocalizationSourceFile> locals = file.Localization;

            if (locals.IsDefaultOrEmpty)
                return null;

            foreach (ILocalizationSourceFile local in locals)
            {
                if (string.Equals(local.LanguageName, preferredLanguage, StringComparison.OrdinalIgnoreCase))
                    return local;
            }

            if (!string.Equals(preferredLanguage, "English", StringComparison.OrdinalIgnoreCase))
            {
                foreach (ILocalizationSourceFile local in locals)
                {
                    if (string.Equals(local.LanguageName, "English", StringComparison.OrdinalIgnoreCase))
                        return local;
                }
            }

            return locals[0];
        }

        /// <summary>
        /// Gets the friendly name for an asset, falling back to its asset name.
        /// </summary>
        /// <param name="preferredLanguage">The language to prioritize, defaulting to 'English'. If this parameter is overridden and the language isn't available, it will fall back to English.</param>
        /// <returns>The first localization file available, or <see langword="null"/> if there are no localization files for this asset.</returns>
        public string GetFriendlyName(IParsingServices services)
        {
            string preferredLanguage = services.ProjectFileProvider.GetPreferredLanguage(file.WorkspaceFile);

            ImmutableArray<ILocalizationSourceFile> locals = file.Localization;

            if (locals.IsDefaultOrEmpty)
                return file.AssetName;

            if (!services.Database.TryFindType(file.ActualType, out DatType? type)
                || type.GetPropertyArray(SpecPropertyContext.Localization) is not { IsDefaultOrEmpty: false } props
                || props.FirstOrDefault(x => x.Key == "Name") is not { } nameProperty)
            {
                return file.AssetName;
            }

            foreach (ILocalizationSourceFile local in locals)
            {
                if (!string.Equals(local.LanguageName, preferredLanguage, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!local.TryGetPropertyValue(nameProperty.Key, out IValueSourceNode? nameValue))
                    continue;

                return nameValue.Value;
            }

            if (!string.Equals(preferredLanguage, "English", StringComparison.OrdinalIgnoreCase))
            {
                foreach (ILocalizationSourceFile local in locals)
                {
                    if (!string.Equals(local.LanguageName, "English", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!local.TryGetPropertyValue(nameProperty.Key, out IValueSourceNode? nameValue))
                        continue;

                    return nameValue.Value;
                }
            }

            return file.AssetName;
        }
    }
}
