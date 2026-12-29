using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Spec;

partial class SpecificationFileReader
{
    public void PrepareUnfinalizedProperty(DatProperty property)
    {
        if (property is DatBundleAsset bundleAsset)
        {
            ReadBundleAssetThirdPass(bundleAsset);
        }
        else
        {
            ReadPropertyThirdPass(property);
        }
    }

    private void ReadPropertyFirstPass<T>(
        in JsonElement root,
        int index,
        string propertyList,
        Func<T, ImmutableArray<DatProperty>> getPropertyListFromChild,
        Func<T, ImmutableArray<DatProperty>.Builder?> getPropertyBuilderFromChild,
        ImmutableArray<DatProperty>.Builder properties,
        SpecPropertyContext context,
        T owner) where T : DatTypeWithProperties, IDatSpecificationObject
    {
        string key = ReadKey(in root, owner, propertyList, index, out bool isImport);

        DatProperty? overriding = null;
        if (!isImport && (!root.TryGetProperty("PreventOverride"u8, out JsonElement element) || element.ValueKind != JsonValueKind.True))
        {
            // find property to override in parent types
            for (DatTypeWithProperties? parentType = owner.BaseType; parentType is T pType && overriding == null; parentType = parentType.BaseType)
            {
                ImmutableArray<DatProperty>.Builder? parentProperties = getPropertyBuilderFromChild(pType);
                if (parentProperties != null)
                {
                    for (int i = 0; i < parentProperties.Count; ++i)
                    {
                        DatProperty p = parentProperties[i];
                        if (string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase))
                        {
                            overriding = p;
                            break;
                        }
                    }
                }
                else
                {
                    ImmutableArray<DatProperty> parentPropertyList = getPropertyListFromChild(pType);
                    for (int i = 0; i < parentPropertyList.Length; ++i)
                    {
                        DatProperty p = parentPropertyList[i];
                        if (string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase))
                        {
                            overriding = p;
                            break;
                        }
                    }
                }
            }

            bool hideInherited = root.TryGetProperty("HideInherited"u8, out element) && element.ValueKind == JsonValueKind.True;
            if (hideInherited || root.TryGetProperty("RequireOverride"u8, out element) && element.ValueKind == JsonValueKind.True)
            {
                if (overriding == null)
                {
                    throw new JsonException(string.Format(Resources.JsonException_OverriddenPropertyNotFound, key, owner.FullName));
                }

                if (hideInherited)
                {
                    properties.Add(DatProperty.Hide(overriding, owner, context));
                    return;
                }
            }
        }

        DatProperty property = DatProperty.Create(key, owner, root, context);
        property.IsImport = isImport;

        // Type
        IPropertyType type;
        if (!root.TryGetProperty("Type"u8, out element)
            || element.ValueKind is not JsonValueKind.String and not JsonValueKind.Object and not JsonValueKind.Array)
        {
            if (overriding == null)
                throw new JsonException(string.Format(Resources.JsonException_PropertyTypeMissing, $"{owner.FullName}.{key}"));

            type = overriding.Type;
        }
        else
        {
            try
            {
                type = ReadTypeReference(in element, owner, property);
            }
            catch
            {
                // type switches and stuff can run in the second pass
                type = new DeferredPropertyType(element);
            }
        }

        property.Type = type;

        property.OverriddenProperty = overriding;

        // SubtypeSwitch
        if (root.TryGetProperty("SubtypeSwitch"u8, out element) && element.ValueKind != JsonValueKind.Null)
        {
            property.SubtypeSwitchPropertyName = element.GetString();
        }

        // AssetPosition
        if (root.TryGetProperty("AssetPosition"u8, out element) && element.ValueKind != JsonValueKind.Null)
        {
            if (!Enum.TryParse(element.GetString(), out AssetDatPropertyPositionExpectation assetPosition))
            {
                throw new JsonException(
                    string.Format(Resources.JsonException_FailedToParseEnum, nameof(AssetDatPropertyPositionExpectation), element.GetString(), $"{property.FullName}.AssetPosition")
                );
            }

            property.AssetPosition = assetPosition;
        }

        // ConfigWarnIfTrue
        if (root.TryGetProperty("ConfigWarnIfTrue", out element) && element.ValueKind != JsonValueKind.Null)
        {
            property.ServerMenuWarnsForTrueValues = element.GetBoolean();
        }

        // Rarity
        if (root.TryGetProperty("Rarity", out element) && element.ValueKind != JsonValueKind.Null)
        {
            const int minRarity = 0, maxRarity = 100;

            int rarity = element.GetInt32();
            if (rarity is > maxRarity or < minRarity)
            {
                throw new JsonException(
                    string.Format(Resources.JsonException_RarityOutOfRange, $"{property.FullName}.Rarity", minRarity, maxRarity)
                );
            }

            property.Rarity = rarity;
        }

        property.SpecificationReadMask = 0;
        properties.Add(property);
    }

    private void ReadPropertySecondPass(DatProperty property)
    {
        if (property.Type is DeferredPropertyType deferredPropertyType)
        {
            property.Type = ReadTypeReference(in deferredPropertyType.Root, property.Owner, property);
        }
    }

    /// <summary>
    /// All properties in the second pass could rely on other properties.
    /// </summary>
    /// <remarks>Can be called multiple times without issue.</remarks>
    private void ReadPropertyThirdPass(DatProperty property)
    {
        JsonElement root = property.DataRoot;
        JsonElement element;

        if (root.ValueKind == JsonValueKind.Undefined)
            return;

        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException($"Expected object DataRoot, property {property.Key} was {root.ValueKind}.");

        // FileCrossRef
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.FileCrossRef) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.FileCrossRef;
            if (root.TryGetProperty("FileCrossRef"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                property.CrossReferenceTarget = Value.TryReadValueFromJson(in element, ValueReadOptions.AssumeProperty, null, ParsingServices, property);
                if (property.CrossReferenceTarget == null)
                {
                    throw new JsonException(
                        string.Format(Resources.JsonException_FailedToParseValue, "Property Reference", $"{property.FullName}.FileCrossRef")
                    );
                }
            }
        }

        // ListReference
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.ListReference) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.ListReference;
            if (root.TryGetProperty("ListReference"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                property.AvailableValuesTarget = Value.TryReadValueFromJson(in element, ValueReadOptions.AssumeProperty | ValueReadOptions.AllowExclamationSuffix, null, ParsingServices, property);
                if (property.AvailableValuesTarget == null)
                {
                    throw new JsonException(
                        string.Format(Resources.JsonException_FailedToParseValue, "Property Reference", $"{property.FullName}.FileCrossRef")
                    );
                }

                property.AvailableValuesTargetIsRequired = element.ValueKind == JsonValueKind.String && element.GetString()!.EndsWith("!", StringComparison.Ordinal);
            }
        }

        // Required
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.Required) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.Required;
            if (root.TryGetProperty("Required"u8, out element) && element.ValueKind is not JsonValueKind.False and not JsonValueKind.Null)
            {
                property.Required = this.ReadValue(in element, BooleanType.Instance, property, $"{property.FullName}.Required");
            }
        }

        // DefaultValue
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.DefaultValue) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.DefaultValue;
            if (root.TryGetProperty("DefaultValue"u8, out element))
            {
                property.DefaultValue = this.ReadValue(in element, property.Type, property, $"{property.FullName}.DefaultValue");
            }
            else if (property.Type is FlagType)
            {
                property.DefaultValue = Value.False;
            }
        }

        // IncludedDefaultValue
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.IncludedDefaultValue) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.IncludedDefaultValue;
            if (root.TryGetProperty("IncludedDefaultValue"u8, out element))
            {
                property.IncludedDefaultValue = this.ReadValue(in element, property.Type, property, $"{property.FullName}.IncludedDefaultValue");
            }
            else if (property.Type is FlagType or BooleanOrFlagType)
            {
                property.IncludedDefaultValue = Value.True;
            }
        }

        // Minimum[Exclusive]
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.Minimum) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.Minimum;
            if (root.TryGetProperty("Minimum"u8, out element))
            {
                property.Minimum = this.ReadValue(in element, StringType.Instance, property, $"{property.FullName}.Minimum");
            }
            else if (root.TryGetProperty("MinimumExclusive"u8, out element))
            {
                property.Minimum = this.ReadValue(in element, StringType.Instance, property, $"{property.FullName}.MinimumExclusive");
                property.MinimumIsExclusive = true;
            }
        }

        // Maximum[Exclusive]
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.Maximum) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.Maximum;
            if (root.TryGetProperty("Maximum"u8, out element))
            {
                property.Maximum = this.ReadValue(in element, StringType.Instance, property, $"{property.FullName}.Maximum");
            }
            else if (root.TryGetProperty("MaximumExclusive"u8, out element))
            {
                property.Maximum = this.ReadValue(in element, StringType.Instance, property, $"{property.FullName}.MaximumExclusive");
                property.MaximumIsExclusive = true;
            }
        }

        // Except
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.Except) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.Except;
            if (root.TryGetProperty("Except"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                int exceptCt = element.GetArrayLength();
                ImmutableArray<IValue>.Builder bldr = ImmutableArray.CreateBuilder<IValue>(exceptCt);
                for (int i = 0; i < exceptCt; ++i)
                {
                    JsonElement except = element[i];
                    bldr.Add(this.ReadValue(in except, property.Type, property, $"{property.FullName}.Except[{i}]"));
                }

                property.Exceptions = bldr.MoveToImmutableOrCopy();
            }
        }

        ReadCommonProperties(property, in root, false);
    }

    /// <summary>
    /// All properties in the second pass could rely on other properties.
    /// </summary>
    /// <remarks>Can be called multiple times without issue.</remarks>
    private static void ReadBundleAssetFirstPass<T>(
        in JsonElement root,
        int index,
        string propertyList,
        T owner) where T : DatTypeWithProperties, IDatTypeWithBundleAssets, IDatSpecificationObject
    {
        string key = ReadKey(in root, owner, propertyList, index, out bool isImport);

        if (!root.TryGetProperty("Type"u8, out JsonElement element) || element.ValueKind != JsonValueKind.String)
        {
            throw new JsonException(string.Format(Resources.JsonException_PropertyTypeMissing, $"{owner.FullName}.{key}"));
        }

        string type = element.GetString()!;

        DatBundleAsset property = DatBundleAsset.Create(key, UnityObjectAssetType.Create(new QualifiedType(type, true)), owner, root);

        property.IsImport = isImport;

        if (root.TryGetProperty("Template"u8, out element) && element.ValueKind == JsonValueKind.True)
        {
            property.IsTemplate = true;
            property.TemplateGroupUniqueValue
                = root.TryGetProperty("TemplateGroupUniqueValue"u8, out element)
                  && element.ValueKind == JsonValueKind.True;

            if (root.TryGetProperty("TemplateGroups", out element) && element.ValueKind != JsonValueKind.Null)
            {
                int amt = element.GetArrayLength();
                ImmutableArray<TemplateGroup>.Builder bldr = ImmutableArray.CreateBuilder<TemplateGroup>(amt);
                for (int i = 0; i < amt; ++i)
                {
                    JsonElement tg = element[i];
                    if (!TemplateGroup.TryReadFromJson(i, in tg, out TemplateGroup? group))
                    {
                        throw new JsonException(string.Format(Resources.JsonException_InvalidTemplateGroup, $"{owner.FullName}.{key}", i));
                    }

                    bldr.Add(group);
                }

                property.TemplateGroups = bldr.MoveToImmutableOrCopy();
            }

            if (property.TemplateGroups.IsDefaultOrEmpty)
            {
                property.TemplateGroups = default;
                property.IsTemplate = false;
                property.TemplateGroupUniqueValue = false;
            }
        }

        owner.BundleAssetsBuilder!.Add(property);
    }

    private void ReadBundleAssetThirdPass(DatBundleAsset property)
    {
        JsonElement root = property.DataRoot;

        if (root.ValueKind == JsonValueKind.Undefined)
            return;

        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException($"Expected object DataRoot, asset {property.Key} was {root.ValueKind}.");

        ReadCommonProperties(property, in root, property.IsTemplate);
    }

    // common properties between bundle assets and normal properties
    private void ReadCommonProperties(DatProperty property, in JsonElement root, bool isTemplateGroup)
    {
        TryReadAliases(property, in root, isTemplateGroup);

        JsonElement element;

        // Description
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.Description) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.Description;
            if (root.TryGetProperty("Description"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                property.Description = this.ReadValue(in element, StringType.Instance, property, $"{property.FullName}.Description");
            }
        }

        // Markdown
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.Markdown) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.Markdown;
            if (root.TryGetProperty("Markdown"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                property.MarkdownDescription = this.ReadValue(in element, StringType.Instance, property, $"{property.FullName}.Markdown");
            }
        }

        // Variable
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.Variable) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.Variable;
            if (root.TryGetProperty("Variable"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                property.Variable = this.ReadValue(in element, StringType.Instance, property, $"{property.FullName}.Variable");
            }
        }

        // Version
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.Version) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.Version;
            if (root.TryGetProperty("Version"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                property.Version = this.ReadValue(in element, VersionType.Instance, property, $"{property.FullName}.Version");
            }
        }

        // Docs
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.Docs) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.Docs;
            if (root.TryGetProperty("Docs"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                property.Docs = this.ReadValue(in element, StringType.Instance, property, $"{property.FullName}.Docs");
            }
        }

        // ExclusiveWith
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.ExclusiveWith) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.ExclusiveWith;
            if (root.TryGetProperty("ExclusiveWith"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                if (element.ValueKind == JsonValueKind.Object)
                {
                    if (!ExclusionCondition.TryReadFromJson(in element, property, ParsingServices, out IExclusionCondition? condition))
                    {
                        throw new JsonException($"Failed to read exclusion condition from \"{property.FullName}.ExclusiveWith\".");
                    }

                    property.ExclusionConditions = ImmutableArray.Create(condition);
                }
                else
                {
                    int conditionCt = element.GetArrayLength();
                    ImmutableArray<IExclusionCondition>.Builder bldr = ImmutableArray.CreateBuilder<IExclusionCondition>(conditionCt);
                    for (int i = 0; i < conditionCt; ++i)
                    {
                        JsonElement cond = element[i];
                        if (!ExclusionCondition.TryReadFromJson(in cond, property, ParsingServices, out IExclusionCondition? condition))
                        {
                            throw new JsonException($"Failed to read exclusion condition from \"{property.FullName}.ExclusiveWith[{i}]\".");
                        }

                        bldr.Add(condition);
                    }

                    property.ExclusionConditions = bldr.MoveToImmutableOrCopy();
                }
            }
        }

        // InclusiveWith
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.InclusiveWith) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.InclusiveWith;
            if (root.TryGetProperty("InclusiveWith"u8, out element) && element.ValueKind != JsonValueKind.Null)
            {
                if (element.ValueKind == JsonValueKind.Object)
                {
                    if (!InclusionCondition.TryReadFromJson(in element, property, ParsingServices, out IInclusionCondition? condition))
                    {
                        throw new JsonException($"Failed to read exclusion condition from \"{property.FullName}.InclusiveWith\".");
                    }

                    property.InclusionConditions = ImmutableArray.Create(condition);
                }
                else
                {
                    int conditionCt = element.GetArrayLength();
                    ImmutableArray<IInclusionCondition>.Builder bldr = ImmutableArray.CreateBuilder<IInclusionCondition>(conditionCt);
                    for (int i = 0; i < conditionCt; ++i)
                    {
                        JsonElement cond = element[i];
                        if (!InclusionCondition.TryReadFromJson(in cond, property, ParsingServices, out IInclusionCondition? condition))
                        {
                            throw new JsonException($"Failed to read exclusion condition from \"{property.FullName}.InclusiveWith[{i}]\".");
                        }

                        bldr.Add(condition);
                    }

                    property.InclusionConditions = bldr.MoveToImmutableOrCopy();
                }
            }
        }

        // Deprecated
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.Deprecated) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.Deprecated;
            if (root.TryGetProperty("Deprecated"u8, out element) && element.ValueKind is not JsonValueKind.False and not JsonValueKind.Null)
            {
                property.Deprecated = this.ReadValue(in element, BooleanType.Instance, property, $"{property.FullName}.Deprecated");
            }
        }

        // Experimental
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.Experimental) == 0)
        {
            property.SpecificationReadMask |= DatPropertySpecificationReadProperties.Experimental;
            if (root.TryGetProperty("Experimental"u8, out element) && element.ValueKind is not JsonValueKind.False and not JsonValueKind.Null)
            {
                property.Experimental = this.ReadValue(in element, BooleanType.Instance, property, $"{property.FullName}.Experimental");
            }
        }
    }

    private static string ReadKey(in JsonElement root, IDatSpecificationObject owner, string propertyList, int index, out bool isImport)
    {
        if (!root.TryGetProperty("Key"u8, out JsonElement element) || element.ValueKind != JsonValueKind.String)
        {
            throw new JsonException(string.Format(
                Resources.JsonException_PropertyKeyMissing,
                $"{owner.FullName}.{propertyList}[{index}]")
            );
        }

        string key = element.GetString()!;
        isImport = string.IsNullOrWhiteSpace(key);
        if (!isImport && key[0] == '#')
        {
            // #This.Key = ""
            if (DataRefs.TryParseDataRef(key,
                    out ReadOnlySpan<char> dataRefRoot,
                    out bool isRootEscaped,
                    out ReadOnlySpan<char> dataRefProperty,
                    out ReadOnlySpan<char> _,
                    out ReadOnlySpan<char> _)
                && !isRootEscaped
                && dataRefRoot.Equals("This", StringComparison.OrdinalIgnoreCase)
                && dataRefProperty.Equals("Key", StringComparison.OrdinalIgnoreCase)
               )
            {
                key = string.Empty;
            }
        }

        return key;
    }

    private void TryReadAliases(DatProperty property, in JsonElement root, bool isTemplateGroup)
    {
        if ((property.SpecificationReadMask & DatPropertySpecificationReadProperties.Aliases) != 0)
            return;

        property.SpecificationReadMask |= DatPropertySpecificationReadProperties.Aliases;

        LegacyExpansionFilter filter = LegacyExpansionFilter.Either;

        // Keys
        if (root.TryGetProperty("KeyLegacyExpansionFilter"u8, out JsonElement element) && element.ValueKind != JsonValueKind.Null)
        {
            if (!Enum.TryParse(element.GetString(), out filter))
            {
                throw new JsonException(
                    string.Format(Resources.JsonException_FailedToParseEnum, nameof(LegacyExpansionFilter), element.GetString(), $"{property.FullName}.KeyLegacyExpansionFilter")
                );
            }
        }
        IValue<bool>? keyCondition = null;

        if (root.TryGetProperty("KeyCondition"u8, out element))
        {
            if (!Conditions.TryReadComplexOrBasicConditionFromJson(in element, ParsingServices, property, out keyCondition))
            {
                throw new JsonException(
                    string.Format(Resources.JsonException_FailedToParseValue, "complex/basic condition", $"{property.FullName}.KeyCondition")
                );
            }
        }

        JsonElement singleAliasElement;
        if (root.TryGetProperty("Aliases"u8, out element) && element.ValueKind != JsonValueKind.Null)
        {
            int aliasCount = element.GetArrayLength();
            DatPropertyKey? singleAlias = null;
            if (root.TryGetProperty("Alias"u8, out singleAliasElement) && singleAliasElement.ValueKind != JsonValueKind.Null)
            {
                singleAlias = ReadAlias(in singleAliasElement, property, -1);
            }

            ImmutableArray<DatPropertyKey>.Builder b = ImmutableArray.CreateBuilder<DatPropertyKey>(aliasCount + 1 + (singleAlias != null ? 1 : 0));
            b.Add(isTemplateGroup ? new DatTemplatePropertyKey(property.Key, filter, keyCondition) : new DatPropertyKey(property.Key, filter, keyCondition));

            for (int i = 0; i < aliasCount; ++i)
            {
                JsonElement aliasObj = element[i];
                b.Add(ReadAlias(in aliasObj, property, i));
            }

            if (singleAlias != null)
                b.Add(singleAlias);

            property.Keys = b.MoveToImmutable();
        }
        else if (root.TryGetProperty("Alias"u8, out singleAliasElement) && singleAliasElement.ValueKind != JsonValueKind.Null)
        {
            DatPropertyKey singleAlias = ReadAlias(in singleAliasElement, property, -1);
            property.Keys = ImmutableArray.Create(
                isTemplateGroup ? new DatTemplatePropertyKey(property.Key, filter, keyCondition) : new DatPropertyKey(property.Key, filter, keyCondition),
                singleAlias
            );
        }
        else if (filter != LegacyExpansionFilter.Either || keyCondition != null || isTemplateGroup)
        {
            property.Keys = ImmutableArray.Create(isTemplateGroup ? new DatTemplatePropertyKey(property.Key, filter, keyCondition) : new DatPropertyKey(property.Key, filter, keyCondition));
        }
        else
        {
            property.Keys = ImmutableArray<DatPropertyKey>.Empty;
        }
    }

    private DatPropertyKey ReadAlias(in JsonElement aliasObj, DatProperty property, int i)
    {
        string? alias = null;
        IValue<bool>? aliasCondition = null;
        LegacyExpansionFilter aliasFilter = LegacyExpansionFilter.Either;
        switch (aliasObj.ValueKind)
        {
            case JsonValueKind.String:
                alias = aliasObj.GetString()!;
                break;

            default:
                if (aliasObj.TryGetProperty("Alias"u8, out JsonElement aliasElement))
                {
                    alias = aliasElement.GetString();
                }

                if (aliasObj.TryGetProperty("LegacyExpansionFilter"u8, out aliasElement))
                {
                    if (!Enum.TryParse(aliasElement.GetString(), out aliasFilter))
                    {
                        throw new JsonException(
                            string.Format(
                                Resources.JsonException_FailedToParseEnum,
                                nameof(LegacyExpansionFilter),
                                aliasElement.GetString(),
                                i == -1 ? $"{property.FullName}.Alias.LegacyExpansionFilter" : $"{property.FullName}.Aliases[{i}].LegacyExpansionFilter")
                        );
                    }
                }

                if (aliasObj.TryGetProperty("Condition"u8, out aliasElement))
                {
                    if (!Conditions.TryReadComplexOrBasicConditionFromJson(in aliasElement, ParsingServices, property, out aliasCondition))
                    {
                        throw new JsonException(
                            string.Format(
                                Resources.JsonException_FailedToParseValue,
                                "Complex or Basic Condition",
                                i == -1 ? $"{property.FullName}.Alias.Condition" : $"{property.FullName}.Aliases[{i}].Condition")
                        );
                    }
                }
                break;
        }

        if (string.IsNullOrEmpty(alias))
        {
            throw new JsonException(
                string.Format(Resources.JsonException_PropertyKeyMissing, $"{property.FullName}.Aliases[{i}]")
            );
        }

        return new DatPropertyKey(alias, aliasFilter, aliasCondition);
    }

    private IPropertyType ReadTypeReference(in JsonElement root, IDatSpecificationObject owner, DatProperty property, bool allowSwitch = true)
    {
        string key = property.Key;
        string? type;
        bool isObject = root.ValueKind == JsonValueKind.Object;
        if (isObject)
        {
            if (!root.TryGetProperty("Type"u8, out JsonElement element)
                || element.ValueKind is not JsonValueKind.String
                || string.IsNullOrWhiteSpace(type = element.GetString()))
            {
                throw new JsonException(string.Format(Resources.JsonException_PropertyTypeMissing, $"{owner.FullName}.{key}.Type{{ ... }}"));
            }
        }
        else if (root.ValueKind == JsonValueKind.String)
        {
            type = root.GetString();
            if (string.IsNullOrEmpty(type))
                throw new JsonException(string.Format(Resources.JsonException_FailedToReadValue, "Type", $"{owner.FullName}.{key}.Type"));
        }
        else
        {
            if (allowSwitch)
                return ReadTypeSwitch(in root, property, key);

            throw new JsonException(string.Format(Resources.JsonException_FailedToReadValue, "Type (No Switches)", $"{owner.FullName}.{key}.Type[ ... ]"));
        }

        string? fileType = null;
        int fileTypeSeparator = type.IndexOf("::", StringComparison.Ordinal);
        if (fileTypeSeparator > 0 && fileTypeSeparator < type.Length - 2)
        {
            fileType = type.Substring(0, fileTypeSeparator);
            type = type.Substring(fileTypeSeparator + 2);
        }

        if (CommonTypes.TypeFactories.TryGetValue(type, out Func<ITypeFactory>? factoryGetter))
        {
            ITypeFactory factory = factoryGetter();
            IType newType = factory.CreateType(in root, type, this, property, key);
            return newType;
        }

        if (type.IndexOf(',') >= 0)
        {
            QualifiedType qualType = new QualifiedType(type, isCaseInsensitive: true);
            DatFileType? file = owner.Owner;
            if (fileType != null)
            {
                file = GetOrReadFileType(new QualifiedType(fileType, true));
            }

            for (; file != null; file = file.Parent)
            {
                if (qualType.Equals(file.TypeName))
                {
                    return file;
                }

                IType? newType = GetOrReadType(file, type, needsSecondPass: false);
                if (newType is DatType dt)
                {
                    return dt;
                }
            }

            //Type clrType = Type.GetType(type, throwOnError: false, ignoreCase: false)!;
            //if (clrType != null && typeof(ITypeFactory).IsAssignableFrom(clrType))
            //{
            //    ITypeFactory factory = (ITypeFactory?)Activator.CreateInstance(clrType, true)!;
            //    IType newType = factory.CreateType(in root, type, this, property, key);
            //    return newType;
            //}
        }
        
        throw new JsonException(string.Format(Resources.JsonException_PropertyTypeNotFound, type, $"{owner.FullName}.{key}.Type"));
    }

    public IType ReadType(in JsonElement root, DatProperty property, string context = "")
    {
        if (ReadTypeReference(in root, property.Owner, property, allowSwitch: false) is IType t)
            return t;

        throw new JsonException(string.Format(Resources.JsonException_FailedToReadValue, "Type", context.Length == 0 ? property.FullName : $"{property.FullName}.{context}"));
    }

    public IValue ReadValue<TDataRefReadContext>(
        in JsonElement root,
        IPropertyType valueType,
        IDatSpecificationObject readObject,
        ref TDataRefReadContext dataRefContext,
        string context = "",
        ValueReadOptions options = ValueReadOptions.Default
    ) where TDataRefReadContext : IDataRefReadContext?
    {
        if (Value.TryReadValueFromJson(in root, options, valueType, ParsingServices, readObject, ref dataRefContext) is { } value)
        {
            return value;
        }

        throw new JsonException(string.Format(Resources.JsonException_FailedToReadValue, valueType, context.Length == 0 ? readObject.FullName : $"{readObject.FullName}.{context}"));
    }

    public IValue<TValue> ReadValue<TValue, TDataRefReadContext>(
        in JsonElement root,
        IType<TValue> valueType,
        IDatSpecificationObject readObject,
        ref TDataRefReadContext dataRefContext,
        string context = "",
        ValueReadOptions options = ValueReadOptions.Default
    ) where TValue : IEquatable<TValue>
      where TDataRefReadContext : IDataRefReadContext?
    {
        if (Value.TryReadValueFromJson(in root, options, valueType, ParsingServices, readObject, ref dataRefContext) is { } value)
        {
            return value;
        }

        throw new JsonException(string.Format(Resources.JsonException_FailedToReadValue, valueType, context.Length == 0 ? readObject.FullName : $"{readObject.FullName}.{context}"));
    }

    private TypeSwitch ReadTypeSwitch(in JsonElement root, DatProperty owner, string key)
    {
        int cases = root.GetArrayLength();
        if (cases <= 0)
        {
            throw new JsonException(string.Format(Resources.JsonException_FailedToReadValue, "Type", $"{owner.FullName}.{key}.Type[]"));
        }

        JsonElement typeElement = default;
        IType<IType> switchType = (IType<IType>)TypeSwitch.ValueTypeFactory.CreateType(in typeElement, TypeSwitch.ValueTypeId, this, owner, key);

        ImmutableArray<ISwitchCase<IType>>.Builder caseArrayBuilder = ImmutableArray.CreateBuilder<ISwitchCase<IType>>(cases);

        for (int i = 0; i < cases; ++i)
        {
            JsonElement caseObj = root[i];
            DataRefs.NilDataRefContext c;
            if (SwitchCase.TryRead(switchType, ParsingServices, owner, in caseObj, ref c) is not { } sw)
            {
                throw new JsonException(string.Format(Resources.JsonException_FailedToReadValue, "Type", $"{owner.FullName}.{key}.Type[{i}]"));
            }

            caseArrayBuilder.Add(sw);
        }

        PropertySearchTrimmingBehavior maxTrimmingBehavior = PropertySearchTrimmingBehavior.ExactPropertyOnly;

        if (switchType is TypeOfType t)
        {
            maxTrimmingBehavior = t.MaximumTrimmingBehavior;
        }

        return new TypeSwitch(switchType, caseArrayBuilder.MoveToImmutable(), maxTrimmingBehavior);
    }

    private static void IndexProperties(ImmutableDictionary<QualifiedType, DatFileType> fileTypes)
    {
        foreach (DatFileType fileType in fileTypes.Values)
        {
            IndexPropertiesForType(fileType);

            foreach (DatTypeWithProperties type in fileType.Types.Values.OfType<DatTypeWithProperties>())
            {
                IndexPropertiesForType(type);
            }
        }
        foreach (DatFileType fileType in fileTypes.Values)
        {
            FinalizeTypeIndices(fileType);

            foreach (DatTypeWithProperties type in fileType.Types.Values.OfType<DatTypeWithProperties>())
            {
                FinalizeTypeIndices(type);
            }
        }
    }

    private static void IndexPropertiesForType(DatTypeWithProperties type)
    {
        PropertyOrderFile.TypeKey tk;
        tk.IsLocalization = false;
        tk.TypeName = type.TypeName.Type;

        int index = 0, localizationIndex = 0;
        for (DatTypeWithProperties? t = type; t != null; t = t.BaseType)
        {
            ImmutableArray<DatProperty> props = t.Properties;
            for (int i = 0; i < props.Length; i++)
            {
                props[i].TryAddIndex(tk, index + i);
            }

            index += props.Length;

            if (t is not IDatTypeWithLocalizationProperties localization)
                continue;

            tk.IsLocalization = true;

            props = localization.LocalizationProperties;
            for (int i = 0; i < props.Length; i++)
            {
                props[i].TryAddIndex(tk, localizationIndex + i);
            }

            tk.IsLocalization = false;
            localizationIndex += props.Length;
        }
    }

    private static void FinalizeTypeIndices(DatTypeWithProperties type)
    {
        foreach (DatProperty prop in type.Properties)
        {
            prop.FinalizeIndex();
        }
        if (type is IDatTypeWithLocalizationProperties lcl)
        {
            foreach (DatProperty prop in lcl.LocalizationProperties)
            {
                prop.FinalizeIndex();
            }
        }
        if (type is IDatTypeWithBundleAssets bndl)
        {
            foreach (DatBundleAsset prop in bndl.BundleAssets)
            {
                prop.FinalizeIndex();
            }
        }
    }
}

[Flags]
internal enum DatPropertySpecificationReadProperties : uint
{
    FileCrossRef = 1 << 0,
    ListReference = 1 << 1,
    Required = 1 << 2,
    DefaultValue = 1 << 3,
    IncludedDefaultValue = 1 << 4,
    Minimum = 1 << 5,
    Maximum = 1 << 6,
    Except = 1 << 7,
    Description = 1 << 8,
    Markdown = 1 << 9,
    Variable = 1 << 10,
    Version = 1 << 11,
    Docs = 1 << 12,
    ExclusiveWith = 1 << 13,
    InclusiveWith = 1 << 14,
    Deprecated = 1 << 15,
    Experimental = 1 << 16,
    Aliases = 1 << 17
}