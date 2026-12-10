using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using UnturnedDat.Data.Properties;

namespace UnturnedDat.Data.Spec;

partial class SpecificationFileReader
{
    private JsonElement _typeRoot;
    private int _currentTypeIndex;
    private List<DatFileType>? _currentFiles;

    public DatFileType? GetOrReadFileType(QualifiedType fileType)
    {
        if (!fileType.IsCaseInsensitive)
            fileType = fileType.CaseInsensitive;

        if (_database is { IsInitialized: true })
        {
            if (_database != null && _database.FileTypes.TryGetValue(fileType, out DatFileType? ft))
                return ft;
        }
        else
        {
            if (_fileTypeBuilder != null && _fileTypeBuilder.TryGetValue(fileType, out DatFileType? ft))
                return ft;

            if (_parsedFiles != null && _parsedFiles.Contains(fileType))
                return null;

            ft = _currentFiles?.Find(x => fileType.Equals(x.TypeName));
            if (ft != null)
                return ft;

            if (_assetFiles != null && _assetFiles.TryGetValue(fileType, out JsonDocument? jsonDoc))
            {
                _parsedFiles?.Add(fileType);
                if (_readInformation != null)
                {
                    // read parent types
                    InverseTypeHierarchy hierarchy = _readInformation.GetParentTypes(fileType);
                    for (int i = hierarchy.ParentTypes.Length - 1; i >= 0; --i)
                    {
                        QualifiedType parentType = hierarchy.ParentTypes[i];

                        if (_assetFiles == null || !_assetFiles.TryGetValue(fileType, out JsonDocument? parentJsonDoc))
                            continue;

                        if (_parsedFiles != null && !_parsedFiles.Add(parentType))
                            continue;

                        _ = ReadFileType(parentJsonDoc, parentType);
                    }
                }

                return ReadFileType(jsonDoc, fileType);
            }
        }

        return null;
    }

    private DatFileType ReadFileType(JsonDocument doc, QualifiedType fileType)
    {
        JsonElement root = doc.RootElement;

        // check that type is correct
        if (root.TryGetProperty("Type"u8, out JsonElement element))
        {
            AssertValueKind(in element, fileType, JsonValueKind.String);
            if (!element.ValueEquals(fileType.Type.AsSpan()))
                throw new JsonException(string.Format(Resources.JsonException_InvalidTypeInDatFileType, element.GetString(), fileType.GetFullTypeName()), "Type", null, null);
        }

        // get parent type from JSON
        DatFileType? parentType = null;
        if (root.TryGetProperty("Parent"u8, out element))
        {
            string? parentTypeStr = element.GetString();
            if (parentTypeStr != null)
            {
                QualifiedType qualifiedType = new QualifiedType(parentTypeStr, isCaseInsensitive: true);
                parentType = GetOrReadFileType(qualifiedType);
                if (parentType == null)
                {
                    throw new JsonException(
                        string.Format(
                            Resources.JsonException_ParentTypeNotFound,
                            parentType,
                            fileType.GetFullTypeName()
                        ), "Parent", null, null
                    );
                }
            }
        }

        bool isAsset = _readInformation != null && _readInformation.IsAssignableFrom(QualifiedType.AssetBaseType, fileType.Type);

        DatFileType type = DatType.CreateFileType(fileType, isAsset, root, parentType, this);
        if (_currentFiles == null)
            _currentFiles = new List<DatFileType>(2) { type };
        else
            _currentFiles.Add(type);
        try
        {
            if (_fileTypeBuilder != null)
            {
                if (_fileTypeBuilder.TryGetValue(fileType, out DatFileType? existing))
                {
                    _logger.LogError(
                        "Duplicate file type name in specification: {0} and {1}.",
                        existing.Id,
                        type.Id
                    );
                }
                else
                {
                    _fileTypeBuilder.Add(fileType, type);
                }
            }

            if (_allTypeBuilder != null)
            {
                if (_allTypeBuilder.TryGetValue(fileType, out DatType? existing))
                {
                    _logger.LogWarning(
                        "Duplicate type name in specification: ({0} from {1}) and ({2}). They're not conflicting since they're defined in different files but may cause issues.",
                        existing.Id,
                        existing.Owner.TypeName,
                        type.Id
                    );
                }
                else
                {
                    _allTypeBuilder.Add(fileType, type);
                }
            }

            if (type is DatAssetFileType assetType)
            {
                // Category
                if (root.TryGetProperty("Category"u8, out element) && element.ValueKind != JsonValueKind.Null)
                    assetType.Category = new AssetCategoryValue(element.GetString()!);
                else
                    assetType.Category = (parentType as DatAssetFileType)?.Category ?? AssetCategoryValue.None;

                // VanillaIdLimit
                if (root.TryGetProperty("VanillaIdLimit"u8, out element) && element.ValueKind != JsonValueKind.Null)
                {
                    ushort id = element.GetUInt16();
                    assetType.VanillaIdLimit = id == 0 ? null : id;
                }
                else
                    assetType.VanillaIdLimit = (parentType as DatAssetFileType)?.VanillaIdLimit;

                // RequireId
                if (root.TryGetProperty("RequireId"u8, out element) && element.ValueKind != JsonValueKind.Null)
                    assetType.RequireId = element.GetBoolean();
                else
                    assetType.RequireId = (parentType as DatAssetFileType)?.RequireId ?? false;

                // HasBundleAssets
                if (root.TryGetProperty("HasBundleAssets"u8, out element) && element.ValueKind != JsonValueKind.Null)
                    assetType.HasBundleAssets = element.GetBoolean();
                else
                    assetType.HasBundleAssets = (parentType as DatAssetFileType)?.HasBundleAssets ?? false;
            }

            // DisplayName
            if (root.TryGetProperty("DisplayName"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                type.DisplayNameIntl = element.GetString()!;
                if (type.DisplayNameIntl.Length == 0)
                    type.DisplayNameIntl = type.TypeName.GetFullTypeName();
            }
            else
            {
                type.DisplayNameIntl = type.TypeName.GetFullTypeName();
            }

            // Docs
            if (root.TryGetProperty("Docs"u8, out element))
                type.Docs = element.GetString();

            // Version
            if (root.TryGetProperty("Version"u8, out element) && element.ValueKind != JsonValueKind.Null)
                type.Version = UnturnedVersion.Parse(element.GetString()!);

            // AutoGeneratedKeys
            if (root.TryGetProperty("AutoGeneratedKeys"u8, out element) && element.ValueKind != JsonValueKind.Null)
                type.AutoGeneratedKeys = element.GetBoolean();

            // OverridableProperties
            if (root.TryGetProperty("OverridableProperties"u8, out element) && element.ValueKind != JsonValueKind.Null)
                type.OverridableProperties = element.GetBoolean();

            if (root.TryGetProperty("Types"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                _typeRoot = element;
                AssertValueKind(in element, fileType, JsonValueKind.Array);
                int typeCount = element.GetArrayLength();
                ImmutableDictionary<QualifiedType, DatType>.Builder typeDictionaryBuilder = ImmutableDictionary.CreateBuilder<QualifiedType, DatType>();
                type.TypesBuilder = typeDictionaryBuilder;

                for (int i = 0; i < typeCount; ++i)
                {
                    _currentTypeIndex = i;
                    ReadTypeFirstPass(in element, i, typeDictionaryBuilder, type);
                }
                _typeRoot = default;
            }

            if (root.TryGetProperty("Properties"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                AssertValueKind(in element, fileType, JsonValueKind.Array);
                int propertyCount = element.GetArrayLength();

                ImmutableArray<DatProperty>.Builder propertyBuilder = ImmutableArray.CreateBuilder<DatProperty>(propertyCount);
                type.PropertiesBuilder = propertyBuilder;

                for (int i = 0; i < propertyCount; ++i)
                {
                    JsonElement prop = element[i];
                    ReadPropertyFirstPass(in prop, i, "Properties", t => t.Properties, t => t.PropertiesBuilder, propertyBuilder, SpecPropertyContext.Property, type);
                }
            }

            if (type is DatAssetFileType assetFile)
            {
                if (root.TryGetProperty("Localization"u8, out element) && element.ValueKind != JsonValueKind.Null)
                {
                    AssertValueKind(in element, fileType, JsonValueKind.Array);
                    int propertyCount = element.GetArrayLength();

                    ImmutableArray<DatProperty>.Builder propertyBuilder = ImmutableArray.CreateBuilder<DatProperty>(propertyCount);
                    assetFile.LocalizationPropertiesBuilder = propertyBuilder;

                    for (int i = 0; i < propertyCount; ++i)
                    {
                        JsonElement prop = element[i];
                        ReadPropertyFirstPass(in prop, i, "Localization", t => t.LocalizationProperties, t => t.LocalizationPropertiesBuilder, propertyBuilder, SpecPropertyContext.Localization, assetFile);
                    }
                }

                if (root.TryGetProperty("BundleAssets"u8, out element) && element.ValueKind != JsonValueKind.Null)
                {
                    AssertValueKind(in element, fileType, JsonValueKind.Array);
                    int propertyCount = element.GetArrayLength();

                    ImmutableArray<DatBundleAsset>.Builder propertyBuilder = ImmutableArray.CreateBuilder<DatBundleAsset>(propertyCount);
                    assetFile.BundleAssetsBuilder = propertyBuilder;

                    for (int i = 0; i < propertyCount; ++i)
                    {
                        JsonElement prop = element[i];
                        ReadBundleAssetFirstPass(in prop, i, "BundleAssets", assetFile);
                    }
                }
            }
        }
        finally
        {
            _currentFiles.Remove(type);
        }

        return type;
    }

    private void ReadTypeSecondPass(DatType type)
    {
        if (type is not DatTypeWithProperties propType)
            return;

        if (propType.PropertiesBuilder != null)
        {
            foreach (DatProperty property in propType.PropertiesBuilder)
            {
                try
                {
                    ReadPropertySecondPass(property);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"Error encountered during the second pass while reading {property.Key}.", ex);
                }
            }
        }

        if (propType is IDatTypeWithLocalizationProperties { LocalizationPropertiesBuilder: { } lclBuilder })
        {
            foreach (DatProperty property in lclBuilder)
            {
                try
                {
                    ReadPropertySecondPass(property);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"Error encountered during the second pass while reading {property.Key}.", ex);
                }
            }
        }
        
        if (propType is not DatFileType { TypesBuilder: { } typeBuilder })
            return;

        foreach (DatTypeWithProperties subType in typeBuilder.Values.OfType<DatTypeWithProperties>())
        {
            try
            {
                ReadTypeSecondPass(subType);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Error encountered during the second pass while reading {subType.TypeName}.", ex);
            }
        }
    }

    private void ReadTypeThirdPass(DatType type)
    {
        if (type is DatCustomType or DatEnumType)
        {
            ReadCustomTypeThirdPass(type);
        }

        if (type is not DatTypeWithProperties propType)
            return;

        if (propType.PropertiesBuilder != null)
        {
            foreach (DatProperty property in propType.PropertiesBuilder)
            {
                try
                {
                    ReadPropertyThirdPass(property);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"Error encountered during the third pass while reading {property.Key}.", ex);
                }
            }
        }

        if (propType is IDatTypeWithLocalizationProperties { LocalizationPropertiesBuilder: { } lclBuilder })
        {
            foreach (DatProperty property in lclBuilder)
            {
                try
                {
                    ReadPropertyThirdPass(property);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"Error encountered during the third pass while reading {property.Key}.", ex);
                }
            }
        }

        if (propType is IDatTypeWithBundleAssets { BundleAssetsBuilder: { } bundleBuilder })
        {
            foreach (DatBundleAsset property in bundleBuilder)
            {
                try
                {
                    ReadBundleAssetThirdPass(property);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"Error encountered during the third pass while reading {property.Key}.", ex);
                }
            }
        }

        if (propType is not DatFileType { TypesBuilder: { } typeBuilder })
            return;

        foreach (DatType subType in typeBuilder.Values)
        {
            try
            {
                ReadTypeThirdPass(subType);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Error encountered during the third pass while reading {subType.TypeName}.", ex);
            }
        }
    }

    private void ReadTypeFourthPass(DatType type)
    {
        if (type is not DatTypeWithProperties propType)
            return;

        if (propType.PropertiesBuilder != null)
        {
            ApplyImports(propType.PropertiesBuilder);
            propType.Properties = propType.PropertiesBuilder.ToImmutable();
            propType.PropertiesBuilder = null;
        }

        if (propType is IDatTypeWithLocalizationProperties { LocalizationPropertiesBuilder: { } lclBuilder } lclType)
        {
            ApplyImports(lclBuilder);
            switch (lclType)
            {
                case DatAssetFileType aft:
                    aft.LocalizationProperties = lclBuilder.ToImmutable();
                    aft.LocalizationPropertiesBuilder = null;
                    break;

                case DatCustomAssetType cat:
                    cat.LocalizationProperties = lclBuilder.ToImmutable();
                    cat.LocalizationPropertiesBuilder = null;
                    break;

                default:
                    throw new InvalidOperationException("Expected a type of DatAssetFileType or DatCustomAssetType.");
            }
        }

        if (propType is IDatTypeWithBundleAssets { BundleAssetsBuilder: { } bundleBuilder } bundleType)
        {
            ApplyImports(bundleBuilder);
            switch (bundleType)
            {
                case DatAssetFileType aft:
                    aft.BundleAssets = bundleBuilder.ToImmutable();
                    aft.BundleAssetsBuilder = null;
                    break;

                case DatCustomAssetType cat:
                    cat.BundleAssets = bundleBuilder.ToImmutable();
                    cat.BundleAssetsBuilder = null;
                    break;

                default:
                    throw new InvalidOperationException("Expected a type of DatAssetFileType or DatCustomAssetType.");
            }
        }

        if (propType is not DatFileType { TypesBuilder: { } typeBuilder } fileType)
            return;

        foreach (DatType subType in typeBuilder.Values)
        {
            try
            {
                ReadTypeFourthPass(subType);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Error encountered during the fourth pass while reading {subType.TypeName}.", ex);
            }
        }

        fileType.Types = typeBuilder.ToImmutable();
        fileType.TypesBuilder = null;
    }

    private static void AssertValueKind(in JsonElement element, QualifiedType type, JsonValueKind kind)
    {
        if (element.ValueKind == kind)
            return;
        
        throw new JsonException(string.Format(Resources.JsonException_InvalidJsonToken, element.ValueKind, kind, type.GetFullTypeName()));
    }

    private static void ApplyImports<T>(ImmutableArray<T>.Builder propertyBuilder, int start = 0, int len = -1)
        where T : DatProperty
    {
        if (len < 0)
            len = propertyBuilder.Count;
        else
            len += start;

        for (int i = start; i < len; ++i)
        {
            T property = propertyBuilder[i];
            if (!property.TryGetImportType(out DatTypeWithProperties? importType))
                continue;

            ImmutableArray<T>.Builder? imported;
            switch (property.Context)
            {
                case SpecPropertyContext.Property:
                case SpecPropertyContext.CrossReferenceProperty:
                    imported = (ImmutableArray<T>.Builder?)(object?)importType.PropertiesBuilder;
                    break;
                case SpecPropertyContext.Localization:
                case SpecPropertyContext.CrossReferenceLocalization:
                    imported = (ImmutableArray<T>.Builder?)(object?)(importType as IDatTypeWithLocalizationProperties).LocalizationPropertiesBuilder;
                    break;
                case SpecPropertyContext.BundleAsset:
                    imported = (ImmutableArray<T>.Builder?)(object?)(importType as IDatTypeWithBundleAssets).BundleAssetsBuilder;
                    break;
                default:
                    continue;
            }

            if (imported == null)
            {
                ImmutableArray<DatProperty> propertyList = importType.GetPropertyArray(property.Context);

                if (propertyList.Length == 0)
                {
                    propertyBuilder.RemoveAt(i);
                    --i;
                    continue;
                }

                propertyBuilder[i] = (T)propertyList[0];
                for (int j = 1; j < propertyList.Length; ++j)
                {
                    propertyBuilder.Insert(i + j, (T)propertyList[j]);
                }

                ApplyImports(propertyBuilder, i, propertyList.Length);

                i += propertyList.Length - 1;
            }
            else
            {
                if (imported.Count == 0)
                {
                    propertyBuilder.RemoveAt(i);
                    --i;
                    continue;
                }

                propertyBuilder[i] = imported[0];
                for (int j = 1; j < imported.Count; ++j)
                {
                    propertyBuilder.Insert(i + j, imported[j]);
                }

                ApplyImports(propertyBuilder, i, imported.Count);

                i += imported.Count - 1;
            }
        }
    }
}

[Flags]
internal enum DatTypeSecondPassReadProperty : uint
{
    StringParseableInfo = 1 << 0
}