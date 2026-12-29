using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using UnturnedDat.Data;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;
using UnturnedDat.LanguageServer.Files;
using UnturnedDat.LanguageServer.Protocol;
using UnturnedDat.LanguageServer.Utility;

namespace UnturnedDat.LanguageServer.Handlers.AssetProperties;

internal class DiscoverAssetPropertiesHandler : IDiscoverAssetPropertiesHandler
{
    private static readonly Container<AssetProperty> Empty = new Container<AssetProperty>(Array.Empty<AssetProperty>());

    private readonly OpenedFileTracker _fileTracker;
    private readonly IParsingServices _parsingServices;
    private readonly StartupWaitUtility _startupWait;

    private const int IconBundleAssets = 1;
    private const int IconError = 2;
    private const int IconClass = 3;
    private const int IconNumber = 4;
    private const int IconEnum = 5;
    private const int IconString = 6;
    private const int IconBoolean = 7;
    private const int IconStruct = 8;
    private const int IconArray = 9;
    private const int IconObject = 10;

    public DiscoverAssetPropertiesHandler(OpenedFileTracker fileTracker, IParsingServices parsingServices, StartupWaitUtility startupWait)
    {
        _fileTracker = fileTracker;
        _parsingServices = parsingServices;
        _startupWait = startupWait;
    }

    private static int GetIconFromType(IType type)
    {
        SymbolKind symbolKind = type.GetSymbolKind();
        return symbolKind switch
        {
            SymbolKind.Class => IconClass,
            SymbolKind.Enum => IconEnum,
            SymbolKind.Interface => IconClass,
            SymbolKind.Constant => IconString,
            SymbolKind.String => IconString,
            SymbolKind.Number => IconNumber,
            SymbolKind.Boolean => IconBoolean,
            SymbolKind.Array => IconArray,
            SymbolKind.Object => IconObject,
            SymbolKind.EnumMember => IconEnum,
            SymbolKind.Struct => IconStruct,
            _ => IconClass
        };
    }

    public async Task<Container<AssetProperty>> Handle(DiscoverAssetPropertiesParams request, CancellationToken cancellationToken)
    {
        await _startupWait.WaitForStartupAsync();

        if (!_fileTracker.TryGetFile(request.Document, out OpenedFile? file))
        {
            return Empty;
        }

        RequestState state = new RequestState();

        ISourceFile sourceFile = file.SourceFile;

        List<AssetProperty> outputProperties = new List<AssetProperty>(64);

        FileEvaluationContext ctx = new FileEvaluationContext(_parsingServices, sourceFile);
        DatFileType fileType = ctx.FileType.Information;

        int headerSize = 0;

        if (_parsingServices.Installation.BundleFeaturesEnabled && fileType is DatAssetFileType { HasBundleAssets: true })
        {
            AssetProperty bundleAssetsHeader = new AssetProperty
            {
                Key = "Bundle Assets",
                Description = Properties.Resources.AssetList_BundleAssetsHeaderTooltip,
                Property = null!,
                IsBundleHeader = true,
                Icon = IconBundleAssets
            };

            outputProperties.Add(bundleAssetsHeader);
            headerSize = 1;
        }

        IAssetSourceFile? assetFile = sourceFile as IAssetSourceFile;
        assetFile ??= (sourceFile as ILocalizationSourceFile)?.Asset;
        if (assetFile != null)
        {
            IDictionarySourceNode? asset = assetFile.GetAssetDataDictionary();
            IDictionarySourceNode? meta = assetFile.GetMetadataDictionary();
            if (meta != null)
                Execute(meta, state, AssetDatPropertyPosition.Metadata, outputProperties);

            if (asset != null)
                Execute(asset, state, AssetDatPropertyPosition.Asset, outputProperties);
            else
                Execute(assetFile, state, AssetDatPropertyPosition.Root, outputProperties);
        }
        else
        {
            Execute(sourceFile, state, AssetDatPropertyPosition.Root, outputProperties);
        }

        QualifiedType actualType = sourceFile.ActualType;
        if (outputProperties.Count > 0 && !actualType.IsNull)
        {
            IPropertyOrderFile orderfile = _parsingServices.ProjectFileProvider.GetScaffoldedOrderfile(file);

            IComparer<AssetProperty> comparer = orderfile.CreateComparer<AssetProperty>(
                actualType,
                sourceFile is ILocalizationSourceFile
                    ? SpecPropertyContext.Localization
                    : SpecPropertyContext.Property,
                x => x.Property!
            );

            outputProperties.Sort(headerSize, outputProperties.Count - headerSize, comparer);
        }

        return new Container<AssetProperty>(outputProperties);
    }

    private void Execute(IDictionarySourceNode dictionary, RequestState state, AssetDatPropertyPosition position, List<AssetProperty> outputProperties)
    {
        FileEvaluationContext ctx = new FileEvaluationContext(_parsingServices, dictionary.File, position);

        DatFileType type = ctx.FileType.Information;

        for (DatTypeWithProperties? childType = type; childType != null; childType = childType.BaseType)
        {
            ImmutableArray<DatProperty> properties = childType.GetPropertyArray(ctx.PropertyContext);
            if (properties.Length == 0)
                continue;

            outputProperties ??= new List<AssetProperty>();

            foreach (DatProperty property in properties)
            {
                if (property is { Type: NullType, AssetPosition: AssetDatPropertyPositionExpectation.Root })
                    continue;

                if (!property.AssetPosition.IsValidPosition(ctx.RootPosition, ctx.FileHasAssetDictionary, ctx.FileHasMetadataDictionary))
                {
                    continue;
                }

                property.Description.TryGetValueAs(ref ctx, out string? desc);
                property.MarkdownDescription.TryGetValueAs(ref ctx, out string? mdDesc);

                AssetProperty prop = new AssetProperty
                {
                    Key = property.Key,
                    Description = desc,
                    Markdown = mdDesc,
                    Property = property
                };

                scoped ValueVisitor v;
                v.Context = ref ctx;
                v.Property = prop;
                v.ParentProperty = property;
                v.Index = -1;
                v.Type = type;

                if (ctx.TryGetTargetPropertyNodeForProperty(property, out IPropertySourceNode? propertyNode))
                {
                    state.ReferencedProperties.Add(propertyNode);
                    v.Node = propertyNode.Value;
                }
                else
                {
                    v.Node = null;
                }

                if (!property.VisitValueUnsafe(ref v, ref ctx, referencedPropertySink: state, missingValueBahvior: TypeParserMissingValueBehavior.FallbackToDefaultValue))
                {
                    v.Type = null;
                }

                if (state.ReferencedProperties.Count > 0)
                {
                    FileRange range = state.ReferencedProperties[0].Range;
                    for (int i = 1; i < state.ReferencedProperties.Count; ++i)
                    {
                        range.Encapsulate(state.ReferencedProperties[i].Range);
                    }

                    prop.Range = range.ToRange();
                }

                ApplyVisitedValues(ref v, prop);

                state.ReferencedProperties.Clear();
                outputProperties.Add(prop);
            }
        }
    }

    private static void ApplyVisitedValues(ref ValueVisitor v, AssetProperty prop)
    {
        if (prop.IsInconclusive)
        {
            if (!string.IsNullOrEmpty(prop.Markdown))
            {
                prop.Markdown += Environment.NewLine + Environment.NewLine + "---" + Environment.NewLine + Environment.NewLine + Properties.Resources.Hover_InconclusiveValue;
            }

            if (string.IsNullOrEmpty(prop.Description))
            {
                prop.Description = Properties.Resources.Hover_InconclusiveValue;
            }
            else
            {
                prop.Description += Environment.NewLine + Properties.Resources.Hover_InconclusiveValue;
            }

            prop.Icon = IconError;
        }
        else if (v.Type == null)
        {
            prop.Icon = IconError;
        }
        else
        {
            prop.Icon = GetIconFromType(v.Type);
        }
    }

    private ref struct ValueVisitor : IValueVisitor, IEquatableArrayVisitor, IDictionaryPairVisitor
    {
        public AssetProperty Property;
        public DatProperty? ParentProperty;
        public int Index;
        public ISourceNode? Node;
        public IType? Type;
        public ref FileEvaluationContext Context;
        public void Accept<TValue>(IType<TValue> type, Optional<TValue> value) where TValue : IEquatable<TValue>
        {
            Type = type;
            if (type is IInconclusiveType)
            {
                Property.IsInconclusive = true;
                Property.Value = null;
                return;
            }

            Accept(value);
        }

        private void Accept<TValue>(Optional<TValue> value) where TValue : IEquatable<TValue>
        {
            if (!value.HasValue)
            {
                Property.Value = JValue.CreateNull();
                return;
            }

            QualifiedType qt;
            bool isAlias = false;
            if (typeof(TValue) == typeof(QualifiedType))
            {
                qt = Unsafe.As<Optional<TValue>, Optional<QualifiedType>>(ref value).Value;
            }
            else if (typeof(TValue) == typeof(QualifiedOrAliasedType))
            {
                ref Optional<QualifiedOrAliasedType> alias = ref Unsafe.As<Optional<TValue>, Optional<QualifiedOrAliasedType>>(ref value);
                qt = alias.Value.Type;
                isAlias = alias.Value.IsAlias;
            }
            else
            {
                qt = QualifiedType.None;
            }

            if (!qt.IsNull)
            {
                AssetInformation assetInfo = Context.Services.Database.Information;
                if (isAlias && assetInfo.AssetAliases.TryGetValue(qt.Type, out QualifiedType aliasedType))
                {
                    qt = aliasedType;
                }

                QualifiedType[]? parentTypes = assetInfo.GetParentTypes(qt).ParentTypes;
                if (parentTypes != null)
                {
                    AssetProperty.TypeHierarchyElement[] hierarchy
                        = new AssetProperty.TypeHierarchyElement[parentTypes.Length + 1];

                    hierarchy[0] = ElementFromType(qt);

                    for (int i = 0; i < parentTypes.Length; ++i)
                    {
                        hierarchy[i + 1] = ElementFromType(parentTypes[i]);
                    }

                    Property.TypeHierarchy = hierarchy;
                }
            }

            if (JsonHelper.TryCreateJValue(value.Value, out JValue? jvalue))
            {
                Property.Value = jvalue;
                return;
            }

            if (TypeConverters.TryGet<TValue>() is { } tc)
            {
                TypeConverterFormatArgs f = TypeConverterFormatArgs.Default;
                Property.Value = JValue.CreateString(tc.Format(value.Value!, ref f));
                return;
            }

            switch (value.Value)
            {
                case DatObjectValue obj:
                    VisitObject(obj);
                    break;
                
                case DatEnumValue enumValue:
                    Property.Value = JValue.CreateString(enumValue.Casing);
                    break;

                case IEquatableArray<TValue> arr:
                    IType? t = Type;
                    arr.Visit(ref this);
                    Type = t;
                    break;

                case IDictionaryPair<TValue> pair:
                    t = Type;
                    Type = null;
                    pair.Visit(ref this);
                    Type = t;
                    break;

                default:
                    Property.Value = JValue.CreateString(value.Value!.ToString());
                    break;
            }
        }

        private AssetProperty.TypeHierarchyElement ElementFromType(QualifiedType type)
        {
            if (Context.Services.Database.AllTypes.TryGetValue(type, out DatType? dt))
            {
                return new AssetProperty.TypeHierarchyElement
                {
                    DisplayName = dt.DisplayName,
                    Type = dt.TypeName
                };
            }

            return new AssetProperty.TypeHierarchyElement { Type = type.Normalized, DisplayName = type.GetTypeName() };
        }

        private void VisitObject(DatObjectValue obj)
        {
            ImmutableArray<DatObjectPropertyValue> props = obj.Properties;
            DatObjectPropertyValue[] arr = props.UnsafeThaw();

            AssetProperty[] container = new AssetProperty[arr.Length];

            FileEvaluationContext ctx;
            if (Node is IPropertySourceNode || Node?.Parent is IListSourceNode)
            {
                Context.CreateSubContext(out ctx, Node);
            }
            else if (ParentProperty != null)
            {
                Context.CreateSubContext(out ctx, ParentProperty, Index);
            }
            else
            {
                ctx = Context;
            }

            scoped ValueVisitor v;
            v.Context = ref Context;
            v.Index = -1;
            v.Type = null;

            for (int i = 0; i < arr.Length; ++i)
            {
                ref DatObjectPropertyValue pair = ref arr[i];

                pair.Property.Description.TryGetValueAs(ref ctx, out string? desc);
                pair.Property.MarkdownDescription.TryGetValueAs(ref ctx, out string? mdDesc);

                v.Node = pair.Node;
                v.Property = new AssetProperty
                {
                    Key = pair.Property.Key,
                    Description = desc,
                    Markdown = mdDesc,
                    Range = pair.Node?.Parent?.Range.ToRange() ?? Node?.Range.ToRange(),
                    Property = pair.Property
                };
                v.ParentProperty = pair.Property;

                pair.Value.VisitValueUnsafe(ref v, ref ctx);
                ApplyVisitedValues(ref v, v.Property);
                container[i] = v.Property;
            }

            Property.Children = container;
        }

        public void Accept<T>(EquatableArray<T> array)
            where T : IEquatable<T>
        {
            T[] arr = array.Array;

            AssetProperty[] container = new AssetProperty[arr.Length];

            scoped ValueVisitor v;
            v.Context = ref Context;
            v.ParentProperty = ParentProperty;
            v.Type = (Type as IListType)?.ElementType;

            for (int i = 0; i < arr.Length; ++i)
            {
                if (Node is not IListSourceNode l || !l.TryGetElement(i, out IAnyValueSourceNode? valueNode))
                    valueNode = null;

                v.Node = valueNode;
                v.Property = new AssetProperty
                {
                    IndexPlusOne = i + 1,
                    Key = string.Empty,
                    Range = valueNode?.Range.ToRange(),
                    Property = ParentProperty!
                };
                v.Index = i;
                
                v.Accept(new Optional<T>(arr[i]));
                ApplyVisitedValues(ref v, v.Property);
                container[i] = v.Property;
            }

            Property.Children = container;
        }

        /// <inheritdoc />
        public void Accept<TElementType>(in DictionaryPair<TElementType> pair)
            where TElementType : IEquatable<TElementType>?
        {
#pragma warning disable CS8631 // Nullabiility mismatch, the Optional<> takes care of it

            Accept(new Optional<TElementType>(pair.Value));

#pragma warning restore CS8631

            if (Property.Value == null)
            {
                Property.Value = new JObject
                {
                    { "key", pair.Key }
                };
                return;
            }

            Property.Value = new JObject
            {
                { "key", pair.Key },
                { "value", Property.Value }
            };
        }
    }

    private class RequestState : IReferencedPropertySink
    {
        public readonly List<IPropertySourceNode> ReferencedProperties = new List<IPropertySourceNode>();

        public void AcceptReferencedProperty(PropertyNodeSpan propertySpan)
        {
            if (propertySpan.PropertyNode != null)
                ReferencedProperties.Add(propertySpan.PropertyNode);
        }

        public void AcceptDereferencedProperty(IPropertySourceNode property)
        {
            ReferencedProperties.Remove(property);
        }
    }
}