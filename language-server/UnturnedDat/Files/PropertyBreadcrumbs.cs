using System;
using System.Buffers;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Files;


/*

General Format (for property 'A'):

   Crumbs: "/Properties[1]/[2]/"
   |Properties
   |[
   |    [
   |        4
   |    ]
   |    [
   |        {
   |            A 7
   |        }
   |        {
   |            A 4
   |        }
   |        {
   |            A 1 <---
   |        }
   |    ]
   |]

   Crumbs: "/Properties/Prop1/"
   |Properties
   |{
   |    Prop1
   |    {
   |        A 1 <---
   |    }
   |}

   Crumbs: "/"
   |A 1 <---

   Crumbs: "/Config/"
   |Config
   |{
   |    A 1 <---
   |}

   Crumbs: "/Properties[1]/[2]"
   |Properties_0_0 4
   |Properties_1_0_A 7
   |Properties_1_1_A 4
   |Properties_1_2_A 1 <---

   Crumbs: "/Config/"
   |Config_A 1 <---
   |Config_B 3

*/

/// <summary>
/// Represents all the properties and indices required to navigate to the root dictionary for a property.
/// </summary>
public readonly struct PropertyBreadcrumbs : IEquatable<PropertyBreadcrumbs>
{
    /// <summary>
    /// An empty breadcrumb list.
    /// </summary>
    // ReSharper disable once UnassignedReadonlyField
    public static readonly PropertyBreadcrumbs Root;

    private readonly PropertyBreadcrumbSection[]? _sections;

    /// <summary>
    /// If the breadcrumb list is empty, meaning the property is part of the root dictionary (or part of the "Asset" or "Metadata" dictionaries for v2 format).
    /// </summary>
    [MemberNotNullWhen(false, nameof(_sections))]
    public bool IsRoot => Length == 0;

    /// <summary>
    /// Number of sections in the breadcrumb list.
    /// </summary>
    public int Length { get; }

    /// <inheritdoc cref="PropertyBreadcrumbsBuilder"/>
    public static ref PropertyBreadcrumbsBuilder Builder([UnscopedRef] out PropertyBreadcrumbsBuilder builder)
    {
        builder = new PropertyBreadcrumbsBuilder(ArrayPool<PropertyBreadcrumbSection>.Shared);
        return ref builder;
    }

    public PropertyBreadcrumbs(params PropertyBreadcrumbSection[]? sections)
    {
        _sections = sections;
        Length = _sections?.Length ?? 0;
    }

    /// <summary>
    /// Get a section from the breadcrumb list.
    /// </summary>
    public ref readonly PropertyBreadcrumbSection this[int index]
    {
        get
        {
            if (_sections == null || index < 0 || index >= _sections.Length)
                throw new ArgumentOutOfRangeException();

            return ref _sections[index];
        }
    }

    /// <summary>
    /// Creates new breadcrumbs with the given key appended to the current breadcrumbs.
    /// </summary>
    /// <param name="key">The key of a dictionary or name of a property.</param>
    /// <param name="index">Index of the list this key leads to, or -1.</param>
    /// <returns>The new breadcrumbs.</returns>
    /// <exception cref="ArgumentNullException"/>
    public PropertyBreadcrumbs Combine(string key, int index = -1, LegacyExpansionFilter filter = LegacyExpansionFilter.Modern)
    {
        if (key == null)
            throw new ArgumentNullException(nameof(key));

        return Combine(new PropertyBreadcrumbSection(key, filter, Math.Max(-1, index)));
    }

    /// <summary>
    /// Creates new breadcrumbs with the given property appended to the current breadcrumbs.
    /// </summary>
    /// <param name="property">The property to evaluate next.</param>
    /// <param name="index">Index of the list this property evaluates to, or -1.</param>
    /// <returns>The new breadcrumbs.</returns>
    /// <exception cref="ArgumentNullException"/>
    public PropertyBreadcrumbs Combine(DatProperty property, int index = -1, LegacyExpansionFilter filter = LegacyExpansionFilter.Modern)
    {
        if (property == null)
            throw new ArgumentNullException(nameof(property));

        return Combine(new PropertyBreadcrumbSection(property, filter, Math.Max(-1, index)));
    }

    /// <summary>
    /// Creates new breadcrumbs with the given list value index appended to the current breadcrumbs.
    /// </summary>
    /// <param name="index">Index within the previous value's list.</param>
    /// <returns>The new breadcrumbs.</returns>
    public PropertyBreadcrumbs Combine(int index, LegacyExpansionFilter filter = LegacyExpansionFilter.Modern)
    {
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));

        return Combine(new PropertyBreadcrumbSection(filter, index));
    }

    /// <summary>
    /// Creates new breadcrumbs with the given node appended to the current breadcrumbs.
    /// </summary>
    /// <param name="node">The property or list element to evaluate next.</param>
    /// <param name="index">Index of the list this property evaluates to, or -1.</param>
    /// <returns>The new breadcrumbs.</returns>
    /// <exception cref="ArgumentException"><paramref name="node"/> must be either a <see cref="IPropertySourceNode"/> or be the direct child of a list.</exception>
    /// <exception cref="ArgumentNullException"/>
    public PropertyBreadcrumbs Combine(ISourceNode node, LegacyExpansionFilter filter = LegacyExpansionFilter.Modern)
    {
        if (node == null)
            throw new ArgumentNullException(nameof(node));

        // must be a property or value in a list
        IListSourceNode? listParent = node.Parent as IListSourceNode;
        if (node is not IPropertySourceNode && listParent == null)
            throw new ArgumentException("Expected either a property or element in a list.", nameof(node));

        if (_sections == null || _sections.Length == 0)
        {
            PropertyBreadcrumbSection section = listParent == null
                ? new PropertyBreadcrumbSection(node, filter, ((IPropertySourceNode)node).Key)
                : new PropertyBreadcrumbSection(node, filter, node.Index, null);

            return new PropertyBreadcrumbs(section);
        }

        if (listParent == null)
        {
            return Combine(new PropertyBreadcrumbSection(node, filter, ((IPropertySourceNode)node).Key));
        }

        ref PropertyBreadcrumbSection previous = ref _sections[^1];
        if ((object?)previous.ParentNode == listParent.Parent && previous.Index < 0 && filter == previous.Filter)
        {
            // previous node is parent of current node
            PropertyBreadcrumbSection[] sections = new PropertyBreadcrumbSection[_sections.Length];
            Array.Copy(_sections, sections, sections.Length);
            sections[^1] = new PropertyBreadcrumbSection(in previous, node.Index);
            return new PropertyBreadcrumbs(sections);
        }

        // Property [ Element ]
        if (node.Parent.Parent is IPropertySourceNode nodeParentProperty)
        {
            return Combine(new PropertyBreadcrumbSection(nodeParentProperty, filter, node.Index, nodeParentProperty.Key));
        }

        // Property [ [ Element ] ]
        return Combine(new PropertyBreadcrumbSection(node.Parent, filter, node.Index, null));
    }

    private PropertyBreadcrumbs Combine(PropertyBreadcrumbSection crumb)
    {
        if (_sections == null || _sections.Length == 0)
        {
            return new PropertyBreadcrumbs(crumb);
        }

        PropertyBreadcrumbSection[] sections = new PropertyBreadcrumbSection[_sections.Length + 1];
        Array.Copy(_sections, 0, sections, 0, _sections.Length);
        sections[^1] = crumb;
        return new PropertyBreadcrumbs(sections);
    }

    /// <summary>
    /// Parses a property with it's optional breadcrumbs from a string such as 'Blueprints[3].InputItems[0].Id'.
    /// </summary>
    /// <remarks>The value returned by this method needs to be further resolved using <see cref="ResolveFromPropertyRef"/> before it can function properly.</remarks>
    /// <param name="propertyRef">The input string to parse.</param>
    /// <param name="propertyName">The name of the property which is located at the returned breadcrumbs.</param>
    /// <returns>The location of the described property.</returns>
    public static PropertyBreadcrumbs FromPropertyRef(ReadOnlySpan<char> propertyRef, out string propertyName, LegacyExpansionFilter filter = LegacyExpansionFilter.Modern)
    {
        return FromPropertyRef(propertyRef, null, out propertyName, filter);
    }

    /// <summary>
    /// Parses a property with it's optional breadcrumbs from a string such as 'Blueprints[3].InputItems[0].Id'.
    /// </summary>
    /// <remarks>The value returned by this method needs to be further resolved using <see cref="ResolveFromPropertyRef"/> before it can function properly.</remarks>
    /// <param name="propertyRef">The input string to parse.</param>
    /// <param name="propertyName">The name of the property which is located at the returned breadcrumbs.</param>
    /// <returns>The location of the described property.</returns>
    public static PropertyBreadcrumbs FromPropertyRef(string propertyRef, out string propertyName, LegacyExpansionFilter filter = LegacyExpansionFilter.Either)
    {
        return FromPropertyRef(propertyRef.AsSpan(), propertyRef, out propertyName, filter);
    }

    private static PropertyBreadcrumbs FromPropertyRef(ReadOnlySpan<char> propertyRef, string? propertyRefStr, out string propertyName, LegacyExpansionFilter filter = LegacyExpansionFilter.Either)
    {
        if (propertyRef.IsEmpty)
        {
            propertyName = string.Empty;
            return Root;
        }

        int ct = 0;
        int escCount = 0;
        bool hasEsc = false;
        for (int i = 0; i < propertyRef.Length; ++i)
        {
            switch (propertyRef[i])
            {
                case '\\':
                    ++escCount;
                    hasEsc = true;
                    break;

                case '.':
                    if (escCount % 2 == 1)
                        break;

                    escCount = 0;
                    ++ct;
                    break;

                case '[':
                    if (escCount % 2 == 1)
                        goto default;

                    escCount = 0;
                    int p = TryParseIndex(propertyRef, i, out int lastIndex, apply: false);
                    if (p == -1)
                        continue;
                    ++ct;
                    i = lastIndex;
                    break;

                default:
                    escCount = 0;
                    break;
            }
        }

        if (ct == 0 && !hasEsc)
        {
            propertyName = propertyRefStr ?? propertyRef.ToString();
            return Root;
        }

        PropertyBreadcrumbSection[] section = ct == 0 ? Array.Empty<PropertyBreadcrumbSection>() : new PropertyBreadcrumbSection[ct];
        int sectionIndex = 0;

        if (hasEsc)
        {
            StringBuilder sb = new StringBuilder();

            escCount = 0;
            for (int i = 0; i < propertyRef.Length; ++i)
            {
                switch (propertyRef[i])
                {
                    case '\\':
                        ++escCount;
                        if (escCount % 2 == 0)
                            sb.Append('\\');
                        break;

                    case '.':
                        if (escCount % 2 == 1)
                            goto default;

                        escCount = 0;
                        section[sectionIndex] = new PropertyBreadcrumbSection(sb.ToString(), filter);
                        ++sectionIndex;
                        sb.Clear();
                        break;

                    case '[':
                        if (escCount % 2 == 1)
                            goto default;

                        escCount = 0;
                        int specifiedIndex = TryParseIndex(propertyRef, i, out int lastIndex, apply: true);
                        if (specifiedIndex == -1)
                            goto default;
                        ref PropertyBreadcrumbSection sec = ref section[sectionIndex];
                        ++sectionIndex;
                        if (sb.Length > 0)
                        {
                            sec = new PropertyBreadcrumbSection(sb.ToString(), filter, specifiedIndex);
                            sb.Clear();
                        }
                        else
                        {
                            sec = new PropertyBreadcrumbSection(filter, specifiedIndex);
                        }
                        i = lastIndex;
                        break;

                    default:
                        escCount = 0;
                        sb.Append(propertyRef[i]);
                        break;
                }
            }

            propertyName = sb.ToString();
        }
        else
        {
            ReadOnlySpan<char> triggerChars = [ '[', '.' ];
            int firstIndex = propertyRef.IndexOfAny(triggerChars);
            if (firstIndex < 0)
            {
                propertyName = propertyRefStr ?? propertyRef.ToString();
                return Root;
            }

            int lastIndex = -1;
            bool hasDictSection = firstIndex > 0;
            while (true)
            {
                int index = lastIndex < 0 ? firstIndex : propertyRef.Slice(lastIndex + 1).IndexOfAny(triggerChars);
                if (index < 0)
                {
                    break;
                }

                index += lastIndex + 1;
                int prevIndex = lastIndex;
                lastIndex = index;

                char c = propertyRef[index];
                switch (c)
                {
                    case '[':

                        int specifiedIndex = TryParseIndex(propertyRef, index, out lastIndex, apply: true);

                        ref PropertyBreadcrumbSection sec = ref section[sectionIndex];
                        ++sectionIndex;
                        if (hasDictSection)
                        {
                            sec = new PropertyBreadcrumbSection(propertyRef.Slice(prevIndex + 1, index - prevIndex - 1).ToString(), filter, specifiedIndex);
                        }
                        else
                        {
                            sec = new PropertyBreadcrumbSection(filter, specifiedIndex);
                        }
                        hasDictSection = propertyRef[lastIndex] == '.';
                        break;

                    case '.':
                        hasDictSection = true;
                        section[sectionIndex] = new PropertyBreadcrumbSection(propertyRef.Slice(prevIndex + 1, index - prevIndex - 1).ToString(), filter);
                        ++sectionIndex;
                        break;
                }
            }

            if (hasDictSection && lastIndex + 1 < propertyRef.Length)
            {
                propertyName = propertyRef.Slice(lastIndex + 1).ToString();
            }
            else
            {
                propertyName = string.Empty;
            }
        }

        if (sectionIndex < section.Length)
        {
            Array.Resize(ref section, sectionIndex);
        }

        return new PropertyBreadcrumbs(section);

        static int TryParseIndex(ReadOnlySpan<char> propertyRef, int index, out int lastIndex, bool apply)
        {
            lastIndex = index;
            int endIndex = propertyRef.Slice(index + 1).IndexOf(']');
            if (endIndex <= 0)
                return -1;

            ReadOnlySpan<char> indexValue = propertyRef.Slice(index + 1, endIndex);
            indexValue = indexValue.Trim();
            bool isFromEnd = indexValue[0] == '^';
            if (isFromEnd)
            {
                indexValue = indexValue[1..];
                indexValue = indexValue.TrimStart();
            }

            endIndex += index + 1;
            lastIndex = endIndex;
            if (endIndex + 1 < propertyRef.Length && propertyRef[endIndex + 1] == '.')
            {
                lastIndex = endIndex + 1;
            }

            int specifiedIndex;
            if (!apply)
            {
                specifiedIndex = 0;
                for (int j = 0; j < indexValue.Length; ++j)
                {
                    if (char.IsDigit(indexValue[j]))
                        continue;

                    specifiedIndex = -1;
                    break;
                }
            }
            else
            {
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
                if (!int.TryParse(indexValue, NumberStyles.None, CultureInfo.InvariantCulture, out specifiedIndex))
#else
                if (!int.TryParse(indexValue.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out specifiedIndex))
#endif
                {
                    lastIndex = index;
                    return -1;
                }
            }

            if (specifiedIndex < 0)
            {
                lastIndex = index;
                return -1;
            }

            return isFromEnd ? -specifiedIndex - 1 : specifiedIndex;
        }
    }

    /// <summary>
    /// Resolves possible properties in-place from this property-ref.
    /// </summary>
    public void ResolveFromPropertyRef(DatType baseType, ref FileEvaluationContext ctx)
    {
        if (IsRoot)
            return;

        DatType? typeOwner = baseType;
        int skipType = 0;

        for (int i = 0; i < _sections.Length; ++i)
        {
            ref PropertyBreadcrumbSection section = ref _sections[i];
            if (typeOwner != null && skipType <= 0)
            {
                DatProperty? property = section.Property as DatProperty;
                if (property == null && section.Property is string propertyName && typeOwner is DatTypeWithProperties typeWithProps)
                {
                    typeWithProps.TryFindPropertyByKey(propertyName, ref ctx, out property, out _);
                }

                if (property == null)
                {
                    typeOwner = null;
                }
                else
                {
                    section = new PropertyBreadcrumbSection(in section, property);
                    IPropertyType? typeOrListType = property.Type;
                    skipType = 0;
                    typeOwner = null;
                    while (typeOrListType != null)
                    {
                        switch (typeOrListType)
                        {
                            case DatType t:
                                typeOwner = t;
                                break;

                            case IListType list:
                                IType? innerType = list.ElementType;
                                if (innerType == null)
                                    break;
                                ++skipType;
                                typeOrListType = innerType;
                                continue;

                            case IDictionaryType dict:
                                innerType = dict.ValueType;
                                if (innerType == null)
                                    break;
                                ++skipType;
                                typeOrListType = innerType;
                                continue;
                        }

                        break;
                    }
                }
            }
            else if (skipType > 0)
            {
                --skipType;
            }
        }
    }

    /// <summary>
    /// Create breadcrums from a specific property or list value node.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="node"/> must be either a <see cref="IPropertySourceNode"/>, a <see cref="IDictionarySourceNode"/>, or the direct child of a list.</exception>
    public static PropertyBreadcrumbs FromNode(ISourceNode node)
    {
        lock (node.File.TreeSync)
        {
            IParentSourceNode parentNode = node switch
            {
                IDictionarySourceNode d => d,
                IListSourceNode l => l,
                IValueSourceNode { Parent: IPropertySourceNode } v => v.Parent.Parent,
                _ => node.Parent
            };

            // property is in root dictionary
            if (ReferenceEquals(parentNode, node.File))
            {
                return Root;
            }

            IDictionarySourceNode? assetData = null, metadata = null;

            // property is in "Asset" or "Metadata" sections
            if (node.File is IAssetSourceFile assetFile)
            {
                assetData = assetFile.GetAssetDataDictionary();
                metadata = assetFile.GetMetadataDictionary();
                if (ReferenceEquals(parentNode, assetData) || ReferenceEquals(parentNode, metadata))
                {
                    return Root;
                }
            }

            int parentCt = 0;
            int sectionCt = 0;
            for (ISourceNode? p = parentNode; p != null && !ReferenceEquals(p, assetData) && !ReferenceEquals(p, metadata); p = p.ParentOrNull)
            {
                ++parentCt;
                if (p is IListSourceNode or IDictionarySourceNode { Parent: IPropertySourceNode })
                    ++sectionCt;
            }

            if (parentCt == 0)
            {
                return Root;
            }

            PropertyBreadcrumbSection[] sections = new PropertyBreadcrumbSection[sectionCt];

            int lastIndex = node.Index;
            IParentSourceNode parent = parentNode;
            for (int i = 0; i < parentCt; ++i)
            {
                switch (parent)
                {
                    case IListSourceNode list:
                        if (list.Parent is IPropertySourceNode propertyNode)
                        {
                            sections[--sectionCt] = new PropertyBreadcrumbSection(propertyNode, LegacyExpansionFilter.Modern, lastIndex, propertyNode.Key);
                        }
                        else
                        {
                            sections[--sectionCt] = new PropertyBreadcrumbSection(list, LegacyExpansionFilter.Modern, lastIndex, null);
                        }
                        lastIndex = parent.Index;
                        break;

                    case IDictionarySourceNode dict:
                        if (dict.Parent is IPropertySourceNode prop)
                        {
                            sections[--sectionCt] = new PropertyBreadcrumbSection(prop, LegacyExpansionFilter.Modern, prop.Key);
                            lastIndex = -1;
                            break;
                        }

                        lastIndex = dict.Index;
                        break;
                }

                parent = parent.Parent;
            }

            return new PropertyBreadcrumbs(sections);
        }
    }
    /*
    public unsafe bool TryVisitContext<TVisitor>(ref FileEvaluationContext ctx, ref TVisitor visitor, DatProperty? finalProperty)
        where TVisitor : IContextualTypeParserVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        if (ctx.FileType.Information == null)
        {
            return false;
        }

        PropertyBreadcrumbs rootBreadcrumbs = ctx.RootBreadcrumbs;
        if (!ctx.TryGetTargetRoot(out IDictionarySourceNode? rootDict))
        {
            return false;
        }

        int rootSectionCount = rootBreadcrumbs._sections?.Length ?? 0;
        int ttlLength = rootSectionCount + (_sections?.Length ?? 0);

        if (ttlLength == 0)
        {
            TypeParserArgs<DatFileValue> parserArgs = new TypeParserArgs<DatFileValue>
            {
                Type = ctx.FileType.Information,
                ParentNode = rootDict,
                ValueNode = rootDict,
                KeyFilter = LegacyExpansionFilter.Either,
                Result = TypeParserResult.Successful
            };
            visitor.Accept(ref parserArgs, ref ctx, null);
            return true;
        }

        ref readonly PropertyBreadcrumbSection section = ref Unsafe.NullRef<PropertyBreadcrumbSection>();
        if (rootSectionCount != 0)
            section = ref rootBreadcrumbs._sections![0];
        else
            section = ref _sections![0];
        
        if (!TryGetNextProperty(in section, ctx.FileType.Information, ref ctx, out DatProperty? property))
        {
            return false;
        }

        ctx.CreateSubContext(out FileEvaluationContext subContext, property, section.Index);

        if (!property.Type.TryEvaluateType(out IType? effectiveType, ref subContext))
        {
            return false;
        }

        IParentSourceNode thisParentNode;
        IAnyValueSourceNode? valueNode = null;

        if (rootDict.TryGetProperty(property, ref subContext, out IPropertySourceNode? propertyNode, section.Filter))
        {
            thisParentNode = propertyNode;
            valueNode = propertyNode.Value;
        }
        else if (effectiveType.TrimmingBehavior <= PropertySearchTrimmingBehavior.CreatesSiblingPropertiesInSameFile)
        {
            return false;
        }
        else
        {
            thisParentNode = rootDict;
        }

        TryVisitContextVisitor<TVisitor> v;
        v.Index = section.Index;
        v.SectionIndex = 1;
        v.RootSections = rootBreadcrumbs._sections;
        v.Sections = _sections;
        v.Result = false;
        v.HasProcessedProperty = true;

#pragma warning disable CS8500
        fixed (TVisitor* visitorPtr = &visitor)
        {
            v.Visitor = visitorPtr;
            if (!effectiveType.VisitContext(
                    ref subContext,
                    ref v,
                    thisParentNode,
                    valueNode,
                    property,
                    section.Filter,
                    missingValueBehavior: TypeParserMissingValueBehavior.FallbackToDefaultValue
                ))
            {
                return false;
            }
        }
#pragma warning restore CS8500

        return v.Result;
    }

    private static bool TryGetNextProperty(
        in PropertyBreadcrumbSection section,
        IType type,
        ref FileEvaluationContext ctx,
        [NotNullWhen(true)] out DatProperty? property)
    {
        switch (section.Property)
        {
            case DatProperty prop:
                property = prop;
                break;

            case string key:
                if (type is not DatTypeWithProperties propType || !propType.TryFindPropertyByKey(key, ref ctx, out property, out _))
                {
                    property = null;
                    return false;
                }
                break;

            default:
                property = null;
                return false;
        }

        return true;
    }

    private unsafe struct TryVisitContextVisitor<TVisitor> : IContextualTypeParserVisitor
        where TVisitor : IContextualTypeParserVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        public int Index;
#pragma warning disable CS8500
        public TVisitor* Visitor;
#pragma warning restore CS8500
        public bool Result;
        public bool HasProcessedProperty;
        public PropertyBreadcrumbSection[]? RootSections;
        public PropertyBreadcrumbSection[]? Sections;
        public int SectionIndex;

        public void Accept<T>(ref TypeParserArgs<T> args, ref FileEvaluationContext ctx, ObjectStackContext? stackContext)
            where T : IEquatable<T>
        {
            scoped ref PropertyBreadcrumbSection section = ref Unsafe.NullRef<PropertyBreadcrumbSection>();

            int c1 = RootSections?.Length ?? 0;
            int c2 = Sections?.Length ?? 0;

            if (SectionIndex < c1)
            {
                section = ref RootSections![SectionIndex];
            }
            else if (SectionIndex - c1 < c2)
            {
                section = ref Sections![SectionIndex - c1];
            }
            else
            {
                Visitor->Accept(ref args, ref ctx, stackContext);
                return;
            }

            switch (stackContext)
            {
                case ObjectStackObjectContext objCtx:
                    if (HasProcessedProperty)
                        return;

                    if (!objCtx.TryParse(out DatObjectValue? objValue))
                        return;

                    if (!TryGetNextProperty(in section, objValue.Type, ref ctx, out DatProperty? property))
                        return;

                    ctx.CreateSubContext(out FileEvaluationContext subContext, property);

                    if (!property.Type.TryEvaluateType(out IType? valueType, ref subContext))
                        return;

                    IParentSourceNode parentNode;
                    IAnyValueSourceNode? valueNode;
                    if (!objValue.TryGetProperty(property, out DatObjectPropertyValue v))
                        return;

                    switch (v.Node)
                    {
                        case IPropertySourceNode prop:
                            parentNode = prop;
                            valueNode = prop.Value;
                            break;

                        case IValueSourceNode stringVal:
                            parentNode = stringVal.Parent;
                            valueNode = null;
                            break;
                        
                        default:
                            parentNode = v.Node as IParentSourceNode ?? args.ParentNode;
                            valueNode = v.Node as IAnyValueSourceNode ?? args.ValueNode;
                            break;
                    }

                    string? baseKey = null;

                    if (objCtx.Context == PropertyResolutionContext.Legacy)
                    {
                        string? parentKey = (parentNode as IPropertySourceNode)?.Key;
                        if (string.IsNullOrEmpty(parentKey))
                            baseKey = property.Key ?? args.BaseKey;
                        else if (string.IsNullOrEmpty(args.BaseKey))
                            baseKey = parentKey;
                        else if (parentKey.StartsWith(args.BaseKey, StringComparison.OrdinalIgnoreCase))
                            baseKey = parentKey.Substring((parentKey.Length > args.BaseKey.Length && parentKey[args.BaseKey.Length] == '_' ? 1 : 0) + args.BaseKey.Length);
                    }

                    if (section.Index != -1)
                    {
                        HasProcessedProperty = true;
                    }
                    else
                    {
                        HasProcessedProperty = false;
                        ++SectionIndex;
                    }

                    valueType.VisitContext(
                        ref subContext,
                        ref this,
                        parentNode,
                        valueNode,
                        property,
                        section.Filter,
                        baseKey,
                        TypeParserMissingValueBehavior.FallbackToDefaultValue
                    );
                    break;

                case ObjectStackListContext listCtx:
                    if (!HasProcessedProperty && section.Property != null)
                        return;

                    int index = PropertyBreadcrumbSection.GetIndexApplyFromEnd(Index, listCtx.Count);
                    if (index < 0 || index >= listCtx.Count)
                        return;

                    if (!listCtx.TryParseElement(index, out IValue? value, out ISourceNode? node) || value.GetValueType() is not { } type)
                        return;

                    property = args.Property;
                    ctx.CreateSubContext(out subContext, index);

                    IParentSourceNode? parent = node?.Parent ?? node as IParentSourceNode;
                    if (parent == null)
                        return;

                    HasProcessedProperty = false;
                    ++SectionIndex;
                    type.VisitContext(
                        ref subContext,
                        ref this,
                        parent,
                        node as IAnyValueSourceNode,
                        property,
                        section.Filter,
                        listCtx.Context == PropertyResolutionContext.Legacy
                            ? SourceNodeExtensions.CombineKeys(args.BaseKey, index.ToString(CultureInfo.InvariantCulture))
                            : null,
                        TypeParserMissingValueBehavior.FallbackToDefaultValue
                    );

                    break;

                case ObjectStackDictionaryContext dictCtx:
                    if (HasProcessedProperty || section.Filter == LegacyExpansionFilter.Legacy)
                        return;

                    if (section.Property is not string propertyName)
                        return;

                    ctx.CreateSubContext(out subContext, propertyName);

                    if (!dictCtx.TryParseKey(propertyName, out value, out IPropertySourceNode? propertyNode)
                        || value.GetValueType() is not { } dictValueType)
                    {
                        return;
                    }

                    if (section.Index != -1)
                    {
                        HasProcessedProperty = true;
                    }
                    else
                    {
                        HasProcessedProperty = false;
                        ++SectionIndex;
                    }

                    dictValueType.VisitContext(
                        ref subContext,
                        ref this,
                        propertyNode ?? args.ValueNode as IParentSourceNode ?? args.ParentNode,
                        propertyNode?.Value,
                        null,
                        LegacyExpansionFilter.Modern,
                        missingValueBehavior: TypeParserMissingValueBehavior.FallbackToDefaultValue
                    );
                    break;
            }
        }
    }
    */
    /// <summary>
    /// Find the parent dictionary and value type of a value node referred to by breadcrumbs.
    /// </summary>
    /// <param name="root">The root dictionary to search from.</param>
    /// <param name="rootType">The object type of the root dictionary.</param>
    /// <param name="dictionaryOrValue">The value being referred to by these breadcrumbs. This is usually a dictionary.</param>
    /// <param name="valueType">The type of object represented by <paramref name="dictionaryOrValue"/>.</param>
    /// <param name="dictTypeProperty">
    /// If the breadcrumbs point to a dictionary object (not a custom type), this will contain the property of the dictionary
    /// (or the last property containing the dicitonary, i.e. in the case of a List of Dictionaries).
    /// </param>
    /// <param name="ctx">Evaluation context.</param>
    /// <returns>Whether or not the breadcrumbs could be fully traced.</returns>
    /// <exception cref="ArgumentNullException"/>
    /// <exception cref="InvalidEnumArgumentException">Invalid property context. Expected 'Property', 'Localization', or 'BundleAsset'.</exception>
    public bool TryTraceRelativeTo(
        IDictionarySourceNode root,
        DatTypeWithProperties rootType,
        [NotNullWhen(true)] out IAnyValueSourceNode? dictionaryOrValue,
        [NotNullWhen(true)] out IType? valueType,
        out DatProperty? dictTypeProperty,
        ref FileEvaluationContext ctx
    )
    {
        if (root == null)
            throw new ArgumentNullException(nameof(root));
        if (rootType == null)
            throw new ArgumentNullException(nameof(rootType));
        if (ctx.Services == null)
            throw new ArgumentNullException(nameof(ctx));

        dictionaryOrValue = null;
        valueType = null;
        dictTypeProperty = null;
        if (IsRoot)
        {
            dictionaryOrValue = root;
            valueType = rootType;
            return true;
        }

        int sectionIndex = 0;
        if (_sections.Length > 0 && _sections[0].IsRootReference)
        {
            sectionIndex = 1;
            if (root.File != root)
            {
                root = root.File;
                QualifiedType actualType = root.File.ActualType;

                // rootType = root.File.Type;
                if (actualType.IsNull
                    || !ctx.Services.Database.TryFindType(actualType, out DatType? datType)
                    || (rootType = (datType as DatTypeWithProperties)!) == null
                   )
                {
                    return false;
                }
            }

            if (_sections.Length == 1)
            {
                dictionaryOrValue = root;
                valueType = rootType;
                return true;
            }
        }

        IDictionarySourceNode current = root;
        DatTypeWithProperties? dictionaryType = rootType;

        // an actual Dictionary<,> value, not just an object that uses a dictionary.
        IDictionaryType? lastDictionaryType = null;

        // a list value that doesn't have a property, such as a list in a list.
        IListSourceNode? lastListValue = null;

        IType? previousResolvedType = null;

        for (; sectionIndex < _sections.Length; ++sectionIndex)
        {
            ref PropertyBreadcrumbSection section = ref _sections[sectionIndex];

            bool alreadyAppliedIndex = false;

            DatProperty? property;
            IPropertyType? propertyType;

            IPropertySourceNode? propertyNode;
            IAnyValueSourceNode? valueNode;

            switch (section.Property)
            {
                case string propertyName:
                    if (lastDictionaryType != null)
                    {
                        if (!current.TryGetProperty(propertyName, out propertyNode))
                        {
                            return false;
                        }

                        valueNode = propertyNode.Value;
                        propertyType = lastDictionaryType.ValueType;
                        lastDictionaryType = null;
                        property = null;
                        dictTypeProperty = null;
                        break;
                    }

                    if (dictionaryType.TryFindPropertyByKey(propertyName, ref ctx, out property, out _))
                    {
                        section = new PropertyBreadcrumbSection(in section, property);
                        goto propLbl;
                    }

                    return false;
                    
                case DatProperty prop:
                    if (lastDictionaryType != null || lastListValue != null)
                    {
                        return false;
                    }

                    property = prop;

                    propLbl:
                    propertyType = property.Type;
                    if (!current.TryGetProperty(property, ref ctx, out propertyNode))
                    {
                        return false;
                    }

                    valueNode = propertyNode.Value;
                    break;

                case null when previousResolvedType is IListType listType:
                    if (lastListValue == null
                        || !lastListValue.TryGetElement(section.Index, out valueNode))
                    {
                        return false;
                    }

                    propertyType = listType.ElementType;
                    alreadyAppliedIndex = true;
                    property = null;
                    dictTypeProperty = null;
                    break;

                default:
                    dictTypeProperty = null;
                    return false;
            }

            if (!propertyType.TryEvaluateType(out IType? type, ref ctx))
            {
                return false;
            }

            if (!alreadyAppliedIndex)
            {
                if (section.Index >= 0)
                {
                    if (type is not IListType listType)
                    {
                        return false;
                    }

                    type = listType.ElementType;
                    if (valueNode is not IListSourceNode listNode || !listNode.TryGetElement(section.Index, out valueNode))
                    {
                        return false;
                    }
                }
                else if (valueNode is IListSourceNode)
                {
                    if (sectionIndex == _sections.Length - 1)
                    {
                        // extra property was added which isn't really needed, handle this gracefully
                        valueType = type;
                        dictionaryOrValue = valueNode;
                        dictTypeProperty = property;
                        return true;
                    }

                    return false;
                }
            }

            if (type is DatCustomType customType && valueNode is IDictionarySourceNode dictNode)
            {
                FileEvaluationContext newContext = ctx;
                newContext.LoadKnownTargetDictionary(dictNode, customType);
                // TODO: do we need a base key here?
                type = customType.ResolveSubType(ref newContext, null);
            }

            lastListValue = null;

            if (sectionIndex == _sections.Length - 1)
            {
                if (type is IDictionaryType)
                {
                    dictTypeProperty = property;
                }

                dictionaryOrValue = valueNode;
                valueType = type;
                return valueNode != null;
            }

            previousResolvedType = type;

            switch (valueNode)
            {
                case IDictionarySourceNode dict:
                    if (type is IDictionaryType dictType)
                    {
                        lastDictionaryType = dictType;
                        dictTypeProperty = property;
                        previousResolvedType = dictType.ValueType;
                    }
                    else
                    {
                        dictionaryType = type as DatTypeWithProperties;
                        dictTypeProperty = null;
                    }

                    current = dict;
                    if (dictionaryType == null)
                        return false;
                    break;

                case IListSourceNode list:
                    lastListValue = list;
                    dictTypeProperty = null;
                    break;

                default:
                    return false;
            }
        }

        throw new InvalidProgramException("Unreachable");
    }

    /// <inheritdoc />
    public bool Equals(PropertyBreadcrumbs other) => Equals(in other);
    public bool Equals(in PropertyBreadcrumbs other)
    {
        if (other.Length != Length) return false;
        if (_sections == null || _sections.Length == 0)
        {
            return other._sections == null || other._sections.Length == 0;
        }

        if (other._sections == null || other._sections.Length == 0)
            return false;

        for (int i = 0; i < _sections.Length; ++i)
        {
            if (!_sections[i].Equals(other._sections[i]))
                return false;
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is PropertyBreadcrumbs c && Equals(in c);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        int hashCode = 0;
        if (_sections != null)
        {
            unchecked
            {
                for (int i = 0; i < _sections.Length; ++i)
                {
                    hashCode ^= _sections[i].GetHashCode() * 397;
                }

                hashCode += _sections.Length * 397;
            }
        }

        return hashCode;
    }

    /// <inheritdoc />
    public override string ToString() => ToString(true);
    public string ToString(bool rootSlash, string? property = null)
    {
        if (_sections == null || _sections.Length == 0)
        {
            if (property != null)
                return rootSlash ? "/" + property : property;
            return rootSlash ? "/" : string.Empty;
        }

        if (_sections.Length == 1)
        {
            if (property != null)
                return rootSlash ? ("/" + _sections[0] + "/" + property) : (_sections[0] + "/" + property);
            return rootSlash ? ("/" + _sections[0] + "/") : (_sections[0] + "/");
        }

        StringBuilder sb = new StringBuilder(_sections.Length * 16);
        for (int i = 0; i < _sections.Length; ++i)
        {
            sb.Append('/');
            _sections[i].WriteToStringBuilder(sb);
        }

        sb.Append('/');
        if (property != null)
            sb.Append(property);
        return rootSlash ? sb.ToString() : sb.ToString(1, sb.Length - 1);
    }
}

/// <summary>
/// A section in a <see cref="PropertyBreadcrumbs"/> list.
/// </summary>
/// <remarks>Lists can optionally define an <see cref="Index"/>, or -1.</remarks>
public struct PropertyBreadcrumbSection : IEquatable<PropertyBreadcrumbSection>
{
    // index or -1
    public int Index;

    // either null, DatProperty, or string (for generic dictionary)
    public readonly object? Property;
    
    // either list or property
    public readonly ISourceNode? ParentNode;
    
    public readonly LegacyExpansionFilter Filter;

    /// <summary>
    /// Whether or not this section is a 'root' reference, as in it's instructs the path to start at the root of the file.
    /// </summary>
    // ReSharper disable once MergeIntoPattern
    public readonly bool IsRootReference => Property is string { Length: 1 } str && str[0] == '~';
    
    internal PropertyBreadcrumbSection(in PropertyBreadcrumbSection other, object? newProperty)
    {
        Index = other.Index;
        Property = newProperty;
        ParentNode = other.ParentNode;
        Filter = other.Filter;
    }
    
    internal PropertyBreadcrumbSection(in PropertyBreadcrumbSection other, int newIndex)
    {
        Index = newIndex;
        Property = other.Property;
        ParentNode = other.ParentNode;
        Filter = other.Filter;
    }

    public PropertyBreadcrumbSection(LegacyExpansionFilter filter, int index)
    {
        Filter = filter;
        Index = index;
    }

    public PropertyBreadcrumbSection(DatProperty property, LegacyExpansionFilter filter)
    {
        Property = property;
        Filter = filter;
        Index = -1;
    }

    public PropertyBreadcrumbSection(DatProperty property, LegacyExpansionFilter filter, int index)
    {
        Property = property;
        Filter = filter;
        Index = index;
    }

    public PropertyBreadcrumbSection(string key, LegacyExpansionFilter filter)
    {
        Property = key;
        Filter = filter;
        Index = -1;
    }

    public PropertyBreadcrumbSection(string key, LegacyExpansionFilter filter, int index)
    {
        Property = key;
        Filter = filter;
        Index = index;
    }

    public PropertyBreadcrumbSection(ISourceNode parentNode, LegacyExpansionFilter filter, string? propertyName)
    {
        ParentNode = parentNode;
        Filter = filter;
        Index = -1;
        Property = propertyName;
    }

    public PropertyBreadcrumbSection(ISourceNode parentNode, LegacyExpansionFilter filter, int index, string? propertyName)
    {
        ParentNode = parentNode;
        Filter = filter;
        Index = index;
        Property = propertyName;
    }

    internal readonly IAnyChildrenSourceNode? GetValueNode()
    {
        IAnyValueSourceNode? value = ParentNode switch
        {
            IPropertySourceNode property => property.Value,
            _ => ParentNode as IAnyValueSourceNode
        };

        if (value == null)
            return null;

        if (value is IListSourceNode list)
        {
            if (Index >= 0)
            {
                return list.TryGetElement(Index, out IAnyValueSourceNode? av) ? av as IAnyChildrenSourceNode : null;
            }
            if (Index < -1)
            {
                return list.TryGetElement(list.Count + Index + 1, out IAnyValueSourceNode? av) ? av as IAnyChildrenSourceNode : null;
            }
        }

        return value as IAnyChildrenSourceNode;
    }

    internal readonly IAnyChildrenSourceNode? GetValueNode(IAnyChildrenSourceNode parentNode, ref FileEvaluationContext ctx)
    {
        if (ParentNode != null && ReferenceEquals(parentNode.File, ParentNode.File))
            return GetValueNode();

        IAnyValueSourceNode? value;
        switch (parentNode)
        {
            case IDictionarySourceNode dict:
                IPropertySourceNode? propSrc;
                switch (Property)
                {
                    default:
                        return null;

                    case string str:
                        if (!dict.TryGetProperty(str, out propSrc))
                            return null;
                        break;

                    case DatProperty prop:
                        if (!dict.TryGetProperty(prop, ref ctx, out propSrc, LegacyExpansionFilter.Modern))
                            return null;
                        break;
                }
                value = propSrc.Value;
                break;

            default:
                value = parentNode;
                break;
        }

        if (value == null)
            return null;

        if (value is IListSourceNode list)
        {
            if (Index >= 0)
            {
                return list.TryGetElement(Index, out IAnyValueSourceNode? av) ? av as IAnyChildrenSourceNode : null;
            }
            if (Index < -1)
            {
                return list.TryGetElement(list.Count + Index + 1, out IAnyValueSourceNode? av) ? av as IAnyChildrenSourceNode : null;
            }
        }

        return value as IAnyChildrenSourceNode;
    }

    /// <inheritdoc />
    public readonly bool Equals(PropertyBreadcrumbSection other) => Equals(in other);

    public readonly bool Equals(in PropertyBreadcrumbSection other) => Index == other.Index
                                                                       && (Property?.Equals(other.Property) ?? (other.Property == null))
                                                                       && Filter == other.Filter
                                                                       && ReferenceEquals(ParentNode, other.ParentNode);

    /// <inheritdoc />
    public readonly override bool Equals(object? obj) => obj is PropertyBreadcrumbSection other && Equals(in other);

    /// <inheritdoc />
    public readonly override int GetHashCode()
    {
        unchecked
        {
            return (Index * 397) ^ (Property?.GetHashCode() ?? 0) ^ ((int)Filter * 397) ^ (ParentNode?.GetHashCode() ?? 0);
        }
    }

    private readonly string GetKey()
    {
        return ParentNode switch
        {
            IPropertySourceNode prop => prop.Key,
            null => Property as string ?? (Property as DatProperty)?.Key ?? string.Empty,
            _ => string.Empty
        };
    }

    public readonly int GetIndex(int count)
    {
        return GetIndexApplyFromEnd(Index, count);
    }

    internal static int GetIndexApplyFromEnd(int index, int count)
    {
        return index switch
        {
            -1 => -1,
            >= 0 => index,
            _ => count - (-index - 1)
        };
    }

    /// <inheritdoc />
    public readonly override string ToString()
    {
        string key = GetKey();
        if (Index < -1)
            return key + "[^" + -(Index + 1) + "]";
        return Index >= 0 ? key + "[" + Index + "]" : key;
    }

    internal readonly void WriteToStringBuilder(StringBuilder sb)
    {
        sb.Append(GetKey());
        if (Index >= 0)
        {
            sb.Append('[').Append(Index).Append(']');
        }
        else if (Index < -1)
        {
            sb.Append("[^").Append(-(Index + 1)).Append(']');
        }
    }
}

/// <summary>
/// Facilitates a fluent API to create a <see cref="PropertyBreadcrumbs"/> value when you don't know the number of sections ahead of time.
/// Uses an <see cref="ArrayPool{T}"/> to dynamically resize the array as you add more sections.
/// <example>
/// <code>
/// // Blueprints_1_Conditions_0/MyProperty
/// PropertyBreadcrumbs breadcrumbs = PropertyReference.Builder(out _)
///     .Property("Blueprints", 1, PropertyResolutionContext.Legacy)
///     .Property("Conditions", 0, PropertyResolutionContext.Legacy)
///     .Build();
/// 
/// // Fishing_Catchable/MyProperty
/// PropertyBreadcrumbs breadcrumbs = PropertyReference.Builder(out _)
///     .Property("Fishing_Catchable")
///     .Build();
/// </code>
/// </example>
/// </summary>
/// <remarks>Call <see cref="Build"/> when you're done.</remarks>
public ref struct PropertyBreadcrumbsBuilder
{
    private ArrayPool<PropertyBreadcrumbSection>? _pool;
    private int _count;
    private PropertyBreadcrumbSection[]? _array;

    internal PropertyBreadcrumbsBuilder(ArrayPool<PropertyBreadcrumbSection> pool)
    {
        _pool = pool;
        _count = 0;
        _array = null;
    }

    /// <summary>
    /// Append a new section to the builder. Better to use other methods instead.
    /// </summary>
    /// <returns>A reference to the original builder.</returns>
    [UnscopedRef]
    [MemberNotNull(nameof(_array))]
    [MemberNotNull(nameof(_pool))]
    public ref PropertyBreadcrumbsBuilder Add(PropertyBreadcrumbSection section)
    {
        ExtendArrayForOne();
        _array[_count] = section;
        ++_count;
        return ref this;
    }

    /// <summary>
    /// Append a property access to the builder.
    /// </summary>
    /// <param name="propertyName">The name of a property to access.</param>
    /// <param name="context">Whether the property is accessed using the modern (dictionary) format or the legacy underscore format.</param>
    /// <returns>A reference to the original builder.</returns>
    [UnscopedRef]
    [MemberNotNull(nameof(_array))]
    [MemberNotNull(nameof(_pool))]
    public ref PropertyBreadcrumbsBuilder Property(string propertyName, LegacyExpansionFilter context = LegacyExpansionFilter.Modern)
    {
        ExtendArrayForOne();
        _array[_count] = new PropertyBreadcrumbSection(propertyName, context);
        ++_count;
        return ref this;
    }

    /// <summary>
    /// Append an indexed property access to the builder.
    /// </summary>
    /// <param name="propertyName">The name of a property to access.</param>
    /// <param name="index">The index within the given property's value to access.</param>
    /// <param name="context">Whether the property is accessed using the modern (dictionary) format or the legacy underscore format.</param>
    /// <returns>A reference to the original builder.</returns>
    [UnscopedRef]
    [MemberNotNull(nameof(_array))]
    [MemberNotNull(nameof(_pool))]
    public ref PropertyBreadcrumbsBuilder PropertyIndex(string propertyName, int index, LegacyExpansionFilter context = LegacyExpansionFilter.Modern)
    {
        ExtendArrayForOne();
        _array[_count] = new PropertyBreadcrumbSection(propertyName, context, index);
        ++_count;
        return ref this;
    }

    /// <summary>
    /// Append an index access to the builder.
    /// </summary>
    /// <param name="index">The index within a value to access.</param>
    /// <param name="context">Whether the property is accessed using the modern (dictionary) format or the legacy underscore format.</param>
    /// <returns>A reference to the original builder.</returns>
    [UnscopedRef]
    [MemberNotNull(nameof(_array))]
    [MemberNotNull(nameof(_pool))]
    public ref PropertyBreadcrumbsBuilder Index(int index, LegacyExpansionFilter context = LegacyExpansionFilter.Modern)
    {
        ExtendArrayForOne();
        _array[_count] = new PropertyBreadcrumbSection((string?)null!, context, index);
        ++_count;
        return ref this;
    }

    /// <summary>
    /// Append a property access to the builder.
    /// </summary>
    /// <param name="propertyName">The name of a property to access.</param>
    /// <param name="context">Whether the property is accessed using the modern (dictionary) format or the legacy underscore format.</param>
    /// <returns>A reference to the original builder.</returns>
    [UnscopedRef]
    [MemberNotNull(nameof(_array))]
    [MemberNotNull(nameof(_pool))]
    public ref PropertyBreadcrumbsBuilder Property(DatProperty property, LegacyExpansionFilter context = LegacyExpansionFilter.Modern)
    {
        ExtendArrayForOne();
        _array[_count] = new PropertyBreadcrumbSection(property, context);
        ++_count;
        return ref this;
    }

    /// <summary>
    /// Append an indexed property access to the builder.
    /// </summary>
    /// <param name="propertyName">The name of a property to access.</param>
    /// <param name="index">The index within the given property's value to access.</param>
    /// <param name="context">Whether the property is accessed using the modern (dictionary) format or the legacy underscore format.</param>
    /// <returns>A reference to the original builder.</returns>
    [UnscopedRef]
    [MemberNotNull(nameof(_array))]
    [MemberNotNull(nameof(_pool))]
    public ref PropertyBreadcrumbsBuilder PropertyIndex(DatProperty property, int index, LegacyExpansionFilter context = LegacyExpansionFilter.Modern)
    {
        ExtendArrayForOne();
        _array[_count] = new PropertyBreadcrumbSection(property, context, index);
        ++_count;
        return ref this;
    }

    /// <summary>
    /// Create a <see cref="PropertyBreadcrumbs"/> from this builder. Also disposes the builder.
    /// </summary>
    public PropertyBreadcrumbs Build()
    {
        AssertNotDisposed();

        PropertyBreadcrumbSection[]? arr = _array;
        if (arr == null)
            return PropertyBreadcrumbs.Root;

        PropertyBreadcrumbSection[] finalArray = new PropertyBreadcrumbSection[_count];
        for (int i = 0; i < _count; ++i)
        {
            finalArray[i] = arr[i];
        }
        Dispose();
        return new PropertyBreadcrumbs(finalArray);
    }

    [MemberNotNull(nameof(_pool))]
    private void AssertNotDisposed()
    {
        if (_pool == null)
            throw new ObjectDisposedException(nameof(PropertyBreadcrumbsBuilder));
    }

    [MemberNotNull(nameof(_array))]
    [MemberNotNull(nameof(_pool))]
    private void ExtendArrayForOne()
    {
        AssertNotDisposed();

        if (_array == null)
        {
            _array = _pool.Rent(4);
        }
        else if (_array.Length == _count)
        {
            PropertyBreadcrumbSection[] oldArray = _array;
            PropertyBreadcrumbSection[] newArray = new PropertyBreadcrumbSection[Math.Max(_array.Length * 2, _count + 1)];
            for (int i = 0; i < _count; ++i)
            {
                newArray[i] = oldArray[i];
                oldArray[i] = default;
            }
            _array = newArray;
            _pool.Return(oldArray, clearArray: false);
        }
    }

    /// <summary>
    /// Cleans up resources used by this builder.
    /// </summary>
    public void Dispose()
    {
        if (_array != null && _pool != null)
        {
            for (int i = 0; i < _count; ++i)
            {
                _array[i] = default;
            }

            _pool.Return(_array, clearArray: false);
        }

        _array = null;
        _count = 0;
        _pool = null;
    }
}