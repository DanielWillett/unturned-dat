using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Values;

/// <summary>
/// A value representing an entire <see cref="ISourceFile"/>.
/// </summary>
public sealed class DatFileValue : IValue<DatFileValue>, IEquatable<DatFileValue>
{
    private readonly ISourceFile _file;

    bool IValue.IsNull => false;

    /// <summary>
    /// This value's file.
    /// </summary>
    public ISourceFile File => _file;

    /// <summary>
    /// The type of file being represented by <see cref="File"/>.
    /// </summary>
    public IType<DatFileValue> Type { get; }

    public DatFileValue(ISourceFile file, IType<DatFileValue> type)
    {
        _file = file;
        Type = type;
    }

    public bool Equals(DatFileValue? other)
    {
        return other != null && _file.Equals(other._file) && Type.Equals(other.Type);
    }

    public bool Equals(IValue? other)
    {
        return Equals(other as DatFileValue);
    }

    public static DatFileValue? FromJsonObject(in JsonElement json, IAssetSpecDatabase database)
    {
        return FromJsonObject(in json, database, null);
    }

    private static DatFileValue? FromJsonObject(in JsonElement json, IAssetSpecDatabase database, IAssetSourceFile? assetFile)
    {
        if (json.ValueKind != JsonValueKind.Object)
            return null;

        string? contents, path, typeName;
        if (!json.TryGetProperty("$udat-range"u8, out JsonElement tempElement)
            || FileRange.TryParseFromJson(in tempElement, out FileRange fileRange)
            || !json.TryGetProperty("$udat-index-start"u8, out tempElement)
            || tempElement.ValueKind != JsonValueKind.Number
            || !tempElement.TryGetInt32(out int indexStart)
            || indexStart < 0
            || !json.TryGetProperty("$udat-index-end"u8, out tempElement)
            || tempElement.ValueKind != JsonValueKind.Number
            || !tempElement.TryGetInt32(out int indexEnd)
            || indexEnd < 0
            || !json.TryGetProperty("$udat-depth"u8, out tempElement)
            || tempElement.ValueKind != JsonValueKind.Number
            || !tempElement.TryGetInt32(out int depth)
            || depth < 0
            || !json.TryGetProperty("$udat-type-code"u8, out tempElement)
            || tempElement.ValueKind != JsonValueKind.Number
            || !tempElement.TryGetInt32(out int type)
            || type is < 0 or > 3
            || !json.TryGetProperty("$udat-contents"u8, out tempElement)
            || tempElement.ValueKind != JsonValueKind.String
            || (contents = tempElement.GetString()) == null
            || !json.TryGetProperty("$udat-path"u8, out tempElement)
            || tempElement.ValueKind != JsonValueKind.String
            || (path = tempElement.GetString()) == null
            || !json.TryGetProperty("$udat-type"u8, out tempElement)
            || tempElement.ValueKind != JsonValueKind.String
            || (typeName = tempElement.GetString()) == null)
        {
            return null;
        }

        if (!database.TryFindType(new QualifiedType(typeName, false), out DatType? t) || t is not DatFileType ft)
        {
            return null;
        }

        OneOrMore<KeyValuePair<string, object?>> additionalProps = OneOrMore<KeyValuePair<string, object?>>.Null;
        if (json.TryGetProperty("$udat-additional-props"u8, out tempElement) && tempElement.ValueKind == JsonValueKind.Object)
        {
#if NET9_0_OR_GREATER
            int ct = tempElement.GetPropertyCount();
            switch (ct)
            {
                case 0: break;

                case 1:
                    using (JsonElement.ObjectEnumerator enumerator = tempElement.EnumerateObject())
                    {
                        enumerator.MoveNext();
                        JsonProperty c = enumerator.Current;
                        if (!JsonHelper.TryReadGenericValue(c.Value, out object? value))
                        {
                            return null;
                        }

                        additionalProps = new OneOrMore<KeyValuePair<string, object?>>(new KeyValuePair<string, object?>(c.Name, value));
                    }

                    break;

                default:
                    KeyValuePair<string, object?>[] additionalPropsArr = new KeyValuePair<string, object?>[ct];
                    using (JsonElement.ObjectEnumerator enumerator = tempElement.EnumerateObject())
                    {
                        for (int i = 0; i < ct; ++i)
                        {
                            enumerator.MoveNext();
                            JsonProperty c = enumerator.Current;
                            if (!JsonHelper.TryReadGenericValue(c.Value, out object? value))
                            {
                                return null;
                            }

                            additionalPropsArr[i] = new KeyValuePair<string, object?>(c.Name, value);
                        }
                    }

                    additionalProps = new OneOrMore<KeyValuePair<string, object?>>(additionalPropsArr);
                    break;
            }
#else
            using PooledList<KeyValuePair<string, object?>> additionalPropsArr = new PooledList<KeyValuePair<string, object?>>();
            foreach (JsonProperty property in tempElement.EnumerateObject())
            {

                if (!JsonHelper.TryReadGenericValue(property.Value, out object? value))
                {
                    return null;
                }

                additionalPropsArr.Add(new KeyValuePair<string, object?>(property.Name, value));
            }

            additionalProps = new OneOrMore<KeyValuePair<string, object?>>(additionalPropsArr);
#endif
        }

        AnySourceNodeProperties props = new AnySourceNodeProperties
        {
            ChildIndex = 0,
            Depth = depth,
            Index = 0,
            FirstCharacterIndex = indexStart,
            LastCharacterIndex = indexEnd,
            Range = fileRange
        };

        ISourceNode[]? nodes = ReadDictionaryNodes(in json, out int count);
        if (nodes == null)
            return null;

        StaticSourceFile wsFile;
        switch (type)
        {
            default:
         // case 0:
                wsFile = new StaticSourceFile(
                    path, database, contents.AsMemory(), SourceNodeTokenizerOptions.None,
                    (file, database, _, _, _) => RootDictionaryNode.Create(file, database!, count, nodes, in props, additionalProps),
                    props,
                    null,
                    null
                );

                return new DatFileValue(wsFile.SourceFile, ft);

            case 1:
                wsFile = new StaticSourceFile(
                    path, database, contents.AsMemory(), SourceNodeTokenizerOptions.None,
                    (file, database, _, _, _) => RootAssetNode.Create(file, database!, count, nodes, in props, additionalProps),
                    props,
                    null,
                    null
                );

                int ct;
                if (json.TryGetProperty("$udat-localizations"u8, out JsonElement element)
                    && element.ValueKind == JsonValueKind.Array
                    && (ct = element.GetArrayLength()) != 0)
                {
                    ImmutableArray<ILocalizationSourceFile>.Builder local = ImmutableArray.CreateBuilder<ILocalizationSourceFile>(ct);
                    for (int i = 0; i < ct; ++i)
                    {
                        DatFileValue? fileValue = FromJsonObject(element[i], database);
                        if (fileValue?._file is not ILocalizationSourceFile lcs2)
                            return null;

                        local.Add(lcs2);
                    }

                    ((RootAssetNode)wsFile.SourceFile).Localization = local.MoveToImmutableOrCopy();
                }
                else
                {
                    ((RootAssetNode)wsFile.SourceFile).Localization = ImmutableArray<ILocalizationSourceFile>.Empty;
                }

                return new DatFileValue(wsFile.SourceFile, ft);

            case 2:
                if (assetFile == null)
                {
                    if (!json.TryGetProperty("$udat-asset"u8, out element) || element.ValueKind != JsonValueKind.Object)
                    {
                        return null;
                    }

                    DatFileValue? assetFileValue = FromJsonObject(in element, database);
                    if (assetFileValue == null)
                        return null;

                    assetFile = assetFileValue._file as IAssetSourceFile;
                }

                if (assetFile == null)
                {
                    return null;
                }

                wsFile = new StaticSourceFile(
                    path, database, contents.AsMemory(), SourceNodeTokenizerOptions.None,
                    (file, database, _, _, _) => RootLocalizationNode.Create(file, assetFile, database!, count, nodes, in props, additionalProps),
                    props,
                    null,
                    null
                );

                return new DatFileValue(wsFile.SourceFile, ft);

            case 3:
                wsFile = new StaticSourceFile(
                    path, database, contents.AsMemory(), SourceNodeTokenizerOptions.SkipLocalizationInAssets,
                    (file, database, _, _, _) => RootAssetNodeSkippedLocalization.Create(file, database!, count, nodes, in props, additionalProps),
                    props,
                    null,
                    null
                );

                return new DatFileValue(wsFile.SourceFile, ft);
        }
    }

    private static ISourceNode[]? ReadDictionaryNodes(in JsonElement json, out int count)
    {
        count = 0;

        using PooledList<ISourceNode> nodeList = new PooledList<ISourceNode>(8);

        int childIndex = 0, index = 0;
        foreach (JsonProperty property in json.EnumerateObject())
        {
            ISourceNode? node;
            if (property.Name.StartsWith("$udat-", StringComparison.Ordinal))
            {
                if (!property.Name.StartsWith("$udat-child-", StringComparison.Ordinal)
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
                    || !int.TryParse(property.Name.AsSpan(12), NumberStyles.None, CultureInfo.InvariantCulture, out int parsedChildIndex)
#else
                    || !int.TryParse(property.Name.Substring(12), NumberStyles.None, CultureInfo.InvariantCulture, out int parsedChildIndex)
#endif
                   )
                {
                    continue;
                }

                if (childIndex != parsedChildIndex)
                {
                    continue;
                }

                node = ReadNode(property.Value, childIndex, -1);
            }
            else
            {
                node = ReadPropertyNode(property.Value, property.Name, index, childIndex);
                ++index;
                ++count;
            }

            if (node == null)
                return null;

            nodeList.Add(node);
            ++childIndex;
        }

        return nodeList.ToArray();
    }

    private static IPropertySourceNode? ReadPropertyNode(in JsonElement json, string key, int index, int childIndex)
    {
        if (json.ValueKind != JsonValueKind.Object)
            return null;

        if (!json.TryGetProperty("$udat-key-range"u8, out JsonElement tempElement)
            || !FileRange.TryParseFromJson(in tempElement, out FileRange fileRange)
            || !json.TryGetProperty("$udat-key-index-start"u8, out tempElement)
            || tempElement.ValueKind != JsonValueKind.Number
            || !tempElement.TryGetInt32(out int indexStart)
            || indexStart < 0
            || !json.TryGetProperty("$udat-key-index-end"u8, out tempElement)
            || tempElement.ValueKind != JsonValueKind.Number
            || !tempElement.TryGetInt32(out int indexEnd)
            || indexEnd < 0
            || !json.TryGetProperty("$udat-key-depth"u8, out tempElement)
            || tempElement.ValueKind != JsonValueKind.Number
            || !tempElement.TryGetInt32(out int depth)
            || depth < 0
            || !json.TryGetProperty("$udat-value"u8, out JsonElement valueElement))
        {
            return null;
        }

        bool isQuoted = json.TryGetProperty("$udat-key-quoted"u8, out tempElement) && tempElement.ValueKind == JsonValueKind.True;

        ISourceNode? value;
        SourceValueType valueType;
        if (valueElement.ValueKind != JsonValueKind.Null)
        {
            value = ReadNode(in valueElement, 0, 0);
            if (value == null)
                return null;

            valueType = value.Type switch
            {
                SourceNodeType.Dictionary or SourceNodeType.DictionaryWithComment => SourceValueType.Dictionary,
                SourceNodeType.List or SourceNodeType.ListWithComment => SourceValueType.List,
                _ => SourceValueType.Value,
            };
        }
        else
        {
            value = null;
            valueType = SourceValueType.Value;
        }

        LazySource lzy = new LazySource(value, valueType);

        if (!TryReadComments(in json, out OneOrMore<Comment> comments))
            return null;

        AnySourceNodeProperties props = new AnySourceNodeProperties
        {
            Index = index,
            ChildIndex = childIndex,
            Depth = depth,
            FirstCharacterIndex = indexStart,
            LastCharacterIndex = indexEnd,
            Range = fileRange
        };

        return PropertyNode.Create(key, isQuoted, lzy, comments, in props);
    }

    private static ISourceNode? ReadNode(in JsonElement json, int index, int childIndex)
    {
        if (json.ValueKind != JsonValueKind.Object
            || !json.TryGetProperty("$udat-range"u8, out JsonElement tempElement)
            || !FileRange.TryParseFromJson(in tempElement, out FileRange fileRange)
            || !json.TryGetProperty("$udat-index-start"u8, out tempElement)
            || tempElement.ValueKind != JsonValueKind.Number
            || !tempElement.TryGetInt32(out int indexStart)
            || indexStart < 0
            || !json.TryGetProperty("$udat-index-end"u8, out tempElement)
            || tempElement.ValueKind != JsonValueKind.Number
            || !tempElement.TryGetInt32(out int indexEnd)
            || indexEnd < 0
            || !json.TryGetProperty("$udat-depth"u8, out tempElement)
            || tempElement.ValueKind != JsonValueKind.Number
            || !tempElement.TryGetInt32(out int depth)
            || depth < 0)
        {
            return null;
        }

        json.TryGetProperty("$udat-value"u8, out JsonElement valueElement);

        if (!TryReadComments(in json, out OneOrMore<Comment> comments))
            return null;

        AnySourceNodeProperties props = new AnySourceNodeProperties
        {
            Index = index,
            ChildIndex = childIndex,
            Depth = depth,
            FirstCharacterIndex = indexStart,
            LastCharacterIndex = indexEnd,
            Range = fileRange
        };

        switch (valueElement.ValueKind)
        {
            case JsonValueKind.Object:
                ISourceNode[]? nodes = ReadDictionaryNodes(in valueElement, out int count);
                if (nodes == null)
                    return null;

                return DictionaryNode.Create(count, nodes, comments, in props);

            case JsonValueKind.Array:
                if (valueElement.ValueKind != JsonValueKind.Array)
                    return null;

                int ct = valueElement.GetArrayLength();
                nodes = new ISourceNode[ct];
                int nodeIndex = 0;
                for (int i = 0; i < ct; ++i)
                {
                    ISourceNode? n = ReadNode(valueElement[i], nodeIndex, i);
                    if (n == null)
                        return null;
                    if (n is IAnyValueSourceNode)
                        ++nodeIndex;
                    nodes[i] = n;
                }

                return ListNode.Create(nodeIndex, nodes, comments, in props);

            case JsonValueKind.String:
                bool isQuoted = json.TryGetProperty("$udat-quoted"u8, out tempElement) && tempElement.ValueKind == JsonValueKind.True;

                if (comments.Length > 1)
                    return null;

                return ValueNode.Create(valueElement.GetString()!, isQuoted, comments.IsNull ? Comment.None : comments.Value, in props);

            default:
                props.Index = -1;
                if (json.TryGetProperty("$udat-lines"u8, out tempElement))
                {
                    if (!comments.IsNull || tempElement.ValueKind != JsonValueKind.Number || !tempElement.TryGetInt32(out int wsLines) || wsLines <= 0)
                        return null;

                    return WhitespaceNode.Create(wsLines, in props);
                }

                if (!comments.IsSingle)
                    return null;

                return CommentOnlyNode.Create(comments.Value, in props);
        }
    }

    public void WriteToJson(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        WriteDictionaryToJson(writer, _file);
    }

    private static void WriteNodeToJson(Utf8JsonWriter writer, ISourceNode node)
    {
        switch (node)
        {
            case IPropertySourceNode property:
                writer.WritePropertyName(property.Key);

                writer.WriteStartObject();

                writer.WritePropertyName("$udat-key-range"u8);
                property.Range.WriteToJson(writer);

                writer.WriteNumber("$udat-key-index-start"u8, property.FirstCharacterIndex);
                writer.WriteNumber("$udat-key-index-end"u8, property.LastCharacterIndex);
                writer.WriteNumber("$udat-key-depth"u8, property.Depth);

                if (property.KeyIsQuoted)
                {
                    writer.WriteBoolean("$udat-key-quoted"u8, true);
                }

                WriteCommentsToJson(writer, property);

                writer.WritePropertyName("$udat-value"u8);
                WriteAnyValueToJson(writer, property.Value);

                writer.WriteEndObject();
                break;

            case IAnyValueSourceNode anyValueNode:
                WriteAnyValueToJson(writer, anyValueNode);
                break;

            default:
                writer.WriteStartObject();

                writer.WritePropertyName("$udat-range"u8);
                node.Range.WriteToJson(writer);

                writer.WriteNumber("$udat-index-start"u8, node.FirstCharacterIndex);
                writer.WriteNumber("$udat-index-end"u8, node.LastCharacterIndex);
                writer.WriteNumber("$udat-depth"u8, node.Depth);
                if (node is IWhiteSpaceSourceNode wsNode)
                {
                    writer.WriteNumber("$udat-lines"u8, wsNode.Lines);
                }

                WriteCommentsToJson(writer, node);

                writer.WriteEndObject();
                break;
        }
    }

    private static void WriteAnyValueToJson(Utf8JsonWriter writer, IAnyValueSourceNode? node)
    {
        if (node == null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartObject();

        writer.WritePropertyName("$udat-range"u8);
        node.Range.WriteToJson(writer);

        writer.WriteNumber("$udat-index-start"u8, node.FirstCharacterIndex);
        writer.WriteNumber("$udat-index-end"u8, node.LastCharacterIndex);
        writer.WriteNumber("$udat-depth"u8, node.Depth);

        writer.WritePropertyName("$udat-value"u8);

        switch (node)
        {
            case IValueSourceNode v:
                writer.WriteStringValue(v.Value);
                if (v.IsQuoted)
                {
                    writer.WritePropertyName("$udat-quoted"u8);
                    writer.WriteBooleanValue(true);
                }
                break;

            case IDictionarySourceNode d:
                WriteDictionaryToJson(writer, d);
                break;

            case IListSourceNode l:
                WriteListToJson(writer, l);
                break;

            default:
                writer.WriteNullValue();
                break;
        }

        WriteCommentsToJson(writer, node);

        writer.WriteEndObject();
    }

    private static bool TryReadComments(in JsonElement json, out OneOrMore<Comment> comments)
    {
        comments = OneOrMore<Comment>.Null;
        if (!json.TryGetProperty("$udat-comments", out JsonElement commentArray))
            return true;

        int ct = commentArray.GetArrayLength();
        switch (ct)
        {
            case 0:
                return true;

            case 1:
                if (!TryReadComment(commentArray[0], out Comment c))
                    return false;
                comments = new OneOrMore<Comment>(c);
                return true;

            default:
                Comment[] commentsArr = new Comment[ct];
                for (int i = 0; i < ct; ++i)
                {
                    if (!TryReadComment(commentArray[i], out commentsArr[i]))
                        return false;
                }

                comments = new OneOrMore<Comment>(commentsArr);
                return true;
        }

        static bool TryReadComment(JsonElement element, out Comment comment)
        {
            string? content;
            if (element.ValueKind != JsonValueKind.Object
                || !element.TryGetProperty("content"u8, out JsonElement tempElement)
                || tempElement.ValueKind != JsonValueKind.String
                || (content = tempElement.GetString()) == null
                || !element.TryGetProperty("pos"u8, out tempElement)
                || tempElement.ValueKind != JsonValueKind.Number
                || !tempElement.TryGetInt32(out int pos)
                || (CommentPosition)pos is not (CommentPosition.NewLine or CommentPosition.EndOfLine or CommentPosition.AfterOpeningBracket)
                || !element.TryGetProperty("slashes"u8, out tempElement)
                || tempElement.ValueKind != JsonValueKind.Number
                || !tempElement.TryGetInt32(out int slashes)
                || slashes < 0
                || !element.TryGetProperty("spaces"u8, out tempElement)
                || tempElement.ValueKind != JsonValueKind.Number
                || !tempElement.TryGetInt32(out int spaces)
                || spaces < 0
                )
            {
                comment = default;
                return false;
            }

            comment = new Comment(new CommentPrefix(slashes, spaces), content, (CommentPosition)pos);
            return true;
        }
    }

    private static void WriteCommentsToJson(Utf8JsonWriter writer, ISourceNode node)
    {
        if (node is not ICommentSourceNode commentNode)
        {
            return;
        }

        OneOrMore<Comment> comments = commentNode.Comments;
        if (comments.IsNull)
            return;

        writer.WriteStartArray("$udat-comments"u8);

        foreach (Comment c in comments)
        {
            writer.WriteStartObject();
            writer.WriteString("content"u8, c.Content);
            writer.WriteNumber("pos"u8, (int)c.Position);
            writer.WriteNumber("slashes"u8, c.Prefix.Slashes);
            writer.WriteNumber("spaces"u8, c.Prefix.Spaces);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteDictionaryToJson(Utf8JsonWriter writer, IDictionarySourceNode dict, bool dontWriteChild = false)
    {
        writer.WriteStartObject();

        if (dict is ISourceFile src)
        {
            writer.WritePropertyName("$udat-path"u8);
            writer.WriteStringValue(src.WorkspaceFile.File);

            writer.WritePropertyName("$udat-contents"u8);
            writer.WriteStringValue(src.WorkspaceFile.GetFullText());

            writer.WritePropertyName("$udat-range"u8);
            src.Range.WriteToJson(writer);

            writer.WriteNumber("$udat-index-start"u8, src.FirstCharacterIndex);
            writer.WriteNumber("$udat-index-end"u8, src.LastCharacterIndex);
            writer.WriteNumber("$udat-depth"u8, src.Depth);
            writer.WriteString("$udat-type"u8, src.ActualType.Type);

            OneOrMore<KeyValuePair<string, object?>> additionalProperties = src.AdditionalProperties;
            if (!additionalProperties.IsNull)
            {
                writer.WriteStartObject("$udat-additional-props"u8);
                
                foreach (KeyValuePair<string, object?> prop in additionalProperties)
                {
                    writer.WritePropertyName(prop.Key);
                    JsonHelper.WriteGenericValue(writer, prop.Value);
                }

                writer.WriteEndObject();
            }

            writer.WritePropertyName("$udat-type-code"u8);
            switch (src)
            {
                case RootAssetNode a:
                    writer.WriteNumberValue(1);
                    ImmutableArray<ILocalizationSourceFile> locals = a.Localization;
                    if (!locals.IsDefaultOrEmpty && !dontWriteChild)
                    {
                        writer.WritePropertyName("$udat-localizations"u8);
                        foreach (ILocalizationSourceFile file in locals)
                        {
                            WriteDictionaryToJson(writer, file, true);
                        }
                    }
                    break;

                case RootLocalizationNode lcl:
                    writer.WriteNumberValue(2);
                    if (!dontWriteChild)
                    {
                        writer.WritePropertyName("$udat-asset"u8);
                        IAssetSourceFile asset = lcl.Asset;
                        WriteDictionaryToJson(writer, asset, true);
                    }
                    break;

                case RootAssetNodeSkippedLocalization:
                    writer.WriteNumberValue(3);
                    break;

                default:
                    writer.WriteNumberValue(0);
                    break;
            }

            WriteCommentsToJson(writer, src);
        }

        int index = 0;
        foreach (ISourceNode node in dict.Children)
        {
            if (node is not IPropertySourceNode)
            {
                writer.WritePropertyName("$udat-child-" + index.ToString(CultureInfo.InvariantCulture));
            }

            WriteNodeToJson(writer, node);
            ++index;
        }

        writer.WriteEndObject();
    }

    private static void WriteListToJson(Utf8JsonWriter writer, IListSourceNode list)
    {
        writer.WriteStartArray();

        foreach (ISourceNode node in list.Children)
        {
            if (node is not IPropertySourceNode)
                WriteNodeToJson(writer, node);
        }

        writer.WriteEndArray();
    }

    bool IValue.VisitConcreteValueUnsafe<TVisitor>(ref TVisitor visitor)
    {
        visitor.Accept(Type, new Optional<DatFileValue>(this));
        return true;
    }

    bool IValue.VisitValueUnsafe<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
    {
        visitor.Accept(Type, new Optional<DatFileValue>(this));
        return true;
    }

    bool IValue.TryCreateConcreteValue(ref FileEvaluationContext ctx, [NotNullWhen(true)] out IValue? value)
    {
        value = this;
        return true;
    }

    bool IValue<DatFileValue>.TryGetConcreteValue(out Optional<DatFileValue> value)
    {
        value = new Optional<DatFileValue>(this);
        return true;
    }

    bool IValue<DatFileValue>.TryEvaluateValue(out Optional<DatFileValue> value, ref FileEvaluationContext ctx)
    {
        value = new Optional<DatFileValue>(this);
        return true;
    }
}