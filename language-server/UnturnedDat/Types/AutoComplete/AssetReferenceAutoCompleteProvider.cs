using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Text;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Types;

internal sealed class AssetReferenceAutoCompleteProvider : IValueAutoCompleteProvider, IDictionaryAutoCompleteProvider
{
    private readonly IAssetReferenceType _type;

    public AssetReferenceAutoCompleteProvider(IAssetReferenceType type)
    {
        _type = type;
    }

    public void GetValueAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        ISourceNode? valueNode,
        IParentSourceNode parentNode,
        int insertIndex,
        in AutoCompleteContext keyContext)
    {
        GetAutoCompleteCandidates(ref ctx, results, alreadyTypedPortion, valueNode, in keyContext, allowThis: true);
    }

    public void GetDictionaryKeyAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        IDictionarySourceNode dictionaryNode,
        IPropertySourceNode? existingPropertyNode,
        int insertIndex,
        in AutoCompleteContext keyContext)
    {
        if (!_type.CanDefineAsObject)
            return;

        bool guid = _type.AcceptsGuids;
        bool id = _type.AcceptsIds;
        bool category = _type.AcceptsCategoryPrefix;

        bool hasNonGuid = false;

        if (guid && dictionaryNode.ContainsProperty("GUID"))
        {
            return;
        }

        if (category && id)
        {
            if (dictionaryNode.ContainsProperty("Type"))
            {
                if (!dictionaryNode.ContainsProperty("ID"))
                    results.Add(new AutoCompleteResult("ID", AutoCompleteResultType.Key, existingPropertyNode, in keyContext) { Flags = AutoCompleteFlags.Preselected });
                hasNonGuid = true;
            }
            else if (dictionaryNode.ContainsProperty("ID"))
            {
                if (!dictionaryNode.ContainsProperty("Type"))
                    results.Add(new AutoCompleteResult("Type", AutoCompleteResultType.Key, existingPropertyNode, in keyContext) { Flags = AutoCompleteFlags.Preselected });
                hasNonGuid = true;
            }
        }
        else if (id)
        {
            if (!dictionaryNode.ContainsProperty("ID"))
                results.Add(new AutoCompleteResult("ID", AutoCompleteResultType.Key, existingPropertyNode, in keyContext) { Flags = guid ? 0 : AutoCompleteFlags.Preselected });
        }
        
        if (guid && !hasNonGuid)
        {
            results.Add(new AutoCompleteResult("GUID", AutoCompleteResultType.Key, existingPropertyNode, in keyContext) { Flags = AutoCompleteFlags.Preselected });
        }
    }

    public void GetDictionaryValueAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion, 
        IPropertySourceNode propertyNode,
        in AutoCompleteContext keyContext)
    {
        if (!_type.CanDefineAsObject)
            return;

        GetAutoCompleteCandidates(ref ctx, results, alreadyTypedPortion, propertyNode.Value as IValueSourceNode, in keyContext, allowThis: false);
    }

    private struct AutoCompleteState
    {
        public List<object> Files;
        public HashSet<Guid> GUIDs;
        public IAssetSpecDatabase Database;
        public OneOrMore<QualifiedType> BaseTypes;
    }

    private void GetAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        ISourceNode? valueNode,
        in AutoCompleteContext keyContext,
        bool allowThis)
    {
        List<object> files = new List<object>(256);

        if (allowThis && _type.SupportsThis)
        {
            Guid? guidOrNull = ctx.File switch
            {
                IAssetSourceFile asset => asset.Guid,
                ILocalizationSourceFile lcl => lcl.Asset.Guid,
                _ => null
            };
            string name = ctx.File switch
            {
                IAssetSourceFile asset => asset.AssetName,
                ILocalizationSourceFile lcl => lcl.Asset.AssetName,
                _ => Path.GetFileNameWithoutExtension(ctx.File.WorkspaceFile.File)
            };

            if (guidOrNull.HasValue)
            {
                KeywordCasingStyle casing = ctx.Services.ProjectFileProvider.GetKeywordCasing(ctx.File.WorkspaceFile);
                results.Add(new AutoCompleteResult(casing == KeywordCasingStyle.LowerCase ? "this" : "This", AutoCompleteResultType.Value, valueNode, in keyContext)
                {
                    InlineDescription = name,
                    Description = Properties.Resources.AutoComplete_Desc_Keyword_This,
                    DescriptionIsMarkdown = true,
                    SortingKey = "0000",
                    ValueType = _type,
                    Flags = AutoCompleteFlags.Keyword | AutoCompleteFlags.Preselected
                });
            }
        }

        OneOrMore<QualifiedType> baseTypes = _type.BaseTypes;

        AutoCompleteState state;
        state.Database = ctx.Services.Database;
        state.Files = files;
        state.BaseTypes = baseTypes;
        state.GUIDs = new HashSet<Guid>(
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_0_OR_GREATER || NET472_OR_GREATER
            256
#endif
        );

        ctx.Services.Workspace.ForEachOpenFile(ref state, static (f, ref state) =>
        {
            if (f is not IAssetSourceFile { Guid: { } guid } assetFile || state.GUIDs.Contains(guid))
                return true;

            QualifiedType fileType = assetFile.ActualType;
            if (state.BaseTypes.IsNull)
            {
                state.Files.Add(f);
                state.GUIDs.Add(guid);
            }
            else
            {
                foreach (QualifiedType type in state.BaseTypes)
                {
                    if (!state.Database.Information.IsAssignableFrom(type, fileType))
                        continue;

                    state.Files.Add(f);
                    state.GUIDs.Add(guid);
                    break;
                }
            }

            return true;
        });

        ctx.Services.Installation.ForEachFile(static (f, state) =>
        {
            Guid guid = f.Guid;
            if (state.GUIDs.Contains(guid))
                return;

            QualifiedType fileType = f.Type;
            if (state.BaseTypes.IsNull)
            {
                state.Files.Add(f);
                state.GUIDs.Add(guid);
            }
            else
            {
                foreach (QualifiedType type in state.BaseTypes)
                {
                    if (!state.Database.Information.IsAssignableFrom(type, fileType))
                        continue;

                    state.Files.Add(f);
                    state.GUIDs.Add(guid);
                    break;
                }
            }
        }, state);

        if (results is List<AutoCompleteResult> r && r.Capacity < r.Count + files.Count)
            r.Capacity = r.Count + files.Count;

        Guid? ignore = null;
        if (_type.PreventSelfReference)
        {
            Guid? guidOrNull = ctx.File switch
            {
                IAssetSourceFile asset => asset.Guid,
                ILocalizationSourceFile lcl => lcl.Asset.Guid,
                _ => null
            };
            if (guidOrNull.HasValue && state.GUIDs.Contains(guidOrNull.Value))
            {
                ignore = guidOrNull;
            }
        }

        ReadOnlySpan<char> alreadyTypedSpan = alreadyTypedPortion.Span;

        GuidStyle guidStyle = ctx.Services.ProjectFileProvider.GetGuidStyle(ctx.File.WorkspaceFile);

        bool acceptsGuids = _type.AcceptsGuids;

        ushort idSearch = 0;
        if (acceptsGuids)
        {
            ReadOnlySpan<char> num = alreadyTypedSpan.Trim();
            int index = num.IndexOf(':'); // skip 'ITEM:'12345 prefix
            if (index >= 0 && index < num.Length - 1)
                num = num.Slice(index + 1);

#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
            ushort.TryParse(num, NumberStyles.Number, CultureInfo.InvariantCulture, out idSearch);
#else
            ushort.TryParse(num.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out idSearch);
#endif
        }

        bool needsCategoryForIds = false;
        if (!acceptsGuids)
        {
            int category = ctx.Services.Database.Information.GetAssetCategory(baseTypes);
            needsCategoryForIds = category <= 0;
        }

        // 8 + 1 + 5
        Span<char> categoryBuffer = stackalloc char[14];

        int order = 0;
        string fmt = "D" + StringHelper.CountDigits(files.Count);
        StringBuilder bldr = new StringBuilder(256);
        foreach (object file in files)
        {
            Guid guid;
            ushort id;
            string assetName, friendlyName;
            QualifiedType type;
            int category;

            switch (file)
            {
                // file open in the IDE
                case IWorkspaceFile { SourceFile: IAssetSourceFile assetFile }:
                    guid = assetFile.Guid!.Value;
                    assetName = assetFile.AssetName;
                    type = assetFile.ActualType;
                    friendlyName = assetFile.GetFriendlyName(ctx.Services);
                    id = assetFile.Id ?? 0;
                    category = assetFile.Category.Index;
                    break;

                // file referenced in i.e. Bundles or a mod
                case DiscoveredDatFile refFile:
                    guid = refFile.Guid;
                    assetName = refFile.Name.ToString();
                    type = refFile.Type;
                    friendlyName = refFile.FriendlyName ?? refFile.AssetName;
                    id = refFile.Id;
                    category = refFile.Category;
                    break;

                default:
                    continue;
            }

            if (ignore.HasValue && guid == ignore.Value)
                continue;

            string? idStr;
            if (acceptsGuids)
            {
                idStr = ProjectFileType.GuidToString(guid, guidStyle);
            }
            else if (id != 0)
            {
                if (needsCategoryForIds)
                {
                    idStr = BuildIdStringWithPrefix(id, category, categoryBuffer);
                    if (idStr == null)
                        continue;
                }
                else
                {
                    idStr = id.ToString(CultureInfo.InvariantCulture);
                }
            }
            else
            {
                continue;
            }

            if (!alreadyTypedSpan.IsEmpty)
            {
                if (!(acceptsGuids ? idStr.AsSpan().Contains(alreadyTypedSpan, StringComparison.OrdinalIgnoreCase) : idSearch != 0 && IdStartsWithSearch(id, idSearch))
                      && !friendlyName.AsSpan().Contains(alreadyTypedSpan, StringComparison.OrdinalIgnoreCase)
                      && (ReferenceEquals(assetName, friendlyName) || !assetName.AsSpan().Contains(alreadyTypedSpan, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
            }

            bldr.Clear();

            string typeName;
            if (ctx.Services.Database.TryFindType(type, out DatType? dt))
            {
                typeName = dt.DisplayName;
            }
            else
            {
                typeName = type.GetTypeName();
            }

            bldr.Append("**").Append(friendlyName).AppendLine("**")
                .Append('\\').AppendLine().AppendLine(typeName)
                ;

            if (id != 0)
            {
                bldr.Append('\\').AppendLine().Append("ID: ").Append(id);
                if (needsCategoryForIds)
                    bldr.Append("(").Append(AssetCategory.Instance.Values[category].Casing);
                bldr.AppendLine();
            }


            // todo source

            results.Add(new AutoCompleteResult(idStr, AutoCompleteResultType.Value, valueNode, in keyContext)
            {
                InlineDescription = assetName,
                Description = bldr.ToString(),
                DescriptionIsMarkdown = true,
                SortingKey = order.ToString(fmt),
                SearchKey = friendlyName,
                ValueType = acceptsGuids ? GuidType.Instance : UInt16Type.Instance
            });
            ++order;
        }
    }

    private static string? BuildIdStringWithPrefix(ushort id, int category, Span<char> categoryBuffer)
    {
        ImmutableArray<DatEnumValue> categories = AssetCategory.Instance.Values;
        if (category <= 0 || category >= categories.Length)
            return null;

        string casing = categories[category].Casing;
        if (casing.Length > 8)
            throw new InvalidProgramException("Expected all categories size <= 8.");
        casing.AsSpan().CopyTo(categoryBuffer);
        categoryBuffer[casing.Length] = ':';
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
                    id.TryFormat(categoryBuffer.Slice(casing.Length + 1), out int charsWritten, provider: CultureInfo.InvariantCulture);
#else
        string idStr2 = id.ToString(CultureInfo.InvariantCulture);
        idStr2.AsSpan().CopyTo(categoryBuffer.Slice(casing.Length + 1));
        int charsWritten = idStr2.Length;
#endif
        return categoryBuffer.Slice(casing.Length + 1 + charsWritten).ToString();
    }

    private static bool IdStartsWithSearch(ushort id, ushort idSearch)
    {
        return id == idSearch || id / 10 == idSearch || id / 100 == idSearch || id / 1000 == idSearch || id / 10000 == idSearch;
    }
}