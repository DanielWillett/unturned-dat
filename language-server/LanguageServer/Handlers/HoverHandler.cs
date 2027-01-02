using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Runtime.CompilerServices;
using System.Text;
using UnturnedDat.Data;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;
using UnturnedDat.LanguageServer.Files;
using UnturnedDat.LanguageServer.Utility;

namespace UnturnedDat.LanguageServer.Handlers;

internal class HoverHandler : IHoverHandler
{
    private readonly FileEvaluationContextFactory _evalFactory;
    private readonly StartupWaitUtility _startupWait;

    /// <inheritdoc />
    HoverRegistrationOptions IRegistration<HoverRegistrationOptions, HoverCapability>.GetRegistrationOptions(
        HoverCapability capability, ClientCapabilities clientCapabilities)
    {
        return new HoverRegistrationOptions
        {
            DocumentSelector = UnturnedDatLanguageServer.AssetFileSelector
        };
    }

    public HoverHandler(FileEvaluationContextFactory evalFactory, StartupWaitUtility startupWait)
    {
        _evalFactory = evalFactory;
        _startupWait = startupWait;
    }

    /// <inheritdoc />
    public async Task<Hover?> Handle(HoverParams request, CancellationToken cancellationToken)
    {
        await _startupWait.WaitForStartupAsync();
        
        cancellationToken.ThrowIfCancellationRequested();

        if (!_evalFactory.TryCreate(
                request.Position,
                request.TextDocument.Uri,
                out FileEvaluationContext ctx,
                out DatProperty? property,
                out PropertyNodeSpan span,
                out ISourceNode? hoverNode,
                out OpenedFile? file,
                out FileModelValue? modelValue
            ) && hoverNode == null)
        {
            return null;
        }

        HoverMarkdownBuilder builder = new HoverMarkdownBuilder(new StringBuilder(128), span.PropertyNode!);

        FileRange range = span.IsDefaultOrEmpty ? default : span.ToFileRange(file!);

        if (property == null)
        {
            builder.UnknownProperty(ref ctx);
        }
        else if (!property.Type.TryEvaluateType(out IType? type, ref ctx))
        {
            builder.UnknownValue(property, type, ref ctx);
        }
        else
        {
            scoped MetadataVisitor metadataVisitor;
            metadataVisitor.Context = ref ctx;
            metadataVisitor.Builder = ref builder;
            metadataVisitor.Property = property;
            metadataVisitor.IsOnValue = hoverNode is IAnyValueSourceNode;
            metadataVisitor.Appended = false;
            metadataVisitor.PropertyNode = span.PropertyNode;
            modelValue?.Value?.VisitValueUnsafe(ref metadataVisitor, ref ctx);

            if (!metadataVisitor.Appended)
            {
                type.Visit(ref metadataVisitor);
            }
            if (!metadataVisitor.Appended)
            {
                builder.UnknownValue(property, type, ref ctx, hasValue: type is NullType);
            }
        }

        return new Hover
        {
            Range = range.ToRange(),
            Contents = new MarkedStringsOrMarkupContent(new MarkupContent
            {
                Kind = MarkupKind.Markdown,
                Value = builder.ToString()
            })
        };
    }

    private ref struct MetadataVisitor : IValueVisitor, ITypeVisitor
    {
        public ref HoverMarkdownBuilder Builder;
        public DatProperty Property;
        public ref FileEvaluationContext Context;
        public IPropertySourceNode? PropertyNode;
        public bool Appended;
        public bool IsOnValue;

        public void Accept<TValue>(IType<TValue> type, Optional<TValue> value) where TValue : IEquatable<TValue>
        {
            Appended = true;

            if (type is IDictionaryType dictType && PropertyNode?.Value is not IDictionarySourceNode && PropertyNode?.Parent is IDictionarySourceNode dict)
            {
                // hovering over a child of a literal dictionary value
                DictionaryMetadataVisitor v;
                v.Builder = ref Builder;
                v.Context = ref Context;
                v.MetadataWasPopulated = false;
                v.Value = value.Value;
                v.Property = Property;
                v.DictionaryType = dictType;
                v.DictionaryNode = dict;
                if (IsOnValue)
                {
                    if ((PropertyNode?.Value?.Parent as IPropertySourceNode)?.Key is { } key)
                    {
                        v.Key = key;
                        v.ValueNode = PropertyNode.Value;
                        v.IsHoveringKey = false;
                        dictType.ValueType.Visit(ref v);
                        if (v.MetadataWasPopulated)
                            return;
                    }
                }
                else
                {
                    if (PropertyNode != null)
                    {
                        v.Key = PropertyNode.Key;
                        v.ValueNode = null;
                        v.IsHoveringKey = true;
                        dictType.ValueType.Visit(ref v);
                        if (v.MetadataWasPopulated)
                            return;
                    }
                }

                Builder.Property(Property, ref Context, type, value, true);
            }
            else
            {
                if (IsOnValue)
                {
                    ValueMetadata<TValue> metadata = type.CreateMetadata(
                        value,
                        PropertyNode?.Value,
                        ref Context,
                        ValueMetadataIncludes.Details,
                        out bool metadataIsPopulated
                    );
                    if (metadataIsPopulated)
                    {
                        Builder.Value(Property, metadata, ref Context);
                        return;
                    }
                }

                Builder.Property(Property, ref Context, type, value, true);
            }
        }

        public void Accept<TValue>(IType<TValue> type) where TValue : IEquatable<TValue>
        {
            // fallback
            Builder.Property(Property, ref Context, type, Optional<TValue>.Null, false);
            Appended = true;
        }
    }

    private ref struct DictionaryMetadataVisitor : ITypeVisitor
    {
        public ref HoverMarkdownBuilder Builder;
        public ref FileEvaluationContext Context;
        public IAnyValueSourceNode? ValueNode;
        public IDictionarySourceNode DictionaryNode;
        public IDictionaryType DictionaryType;
        public DatProperty Property;
        public string Key;
        public bool IsHoveringKey;
        public bool MetadataWasPopulated;
        public object? Value;
        public void Accept<TValue>(IType<TValue> type) where TValue : IEquatable<TValue>
        {
            if (Value is not EquatableArray<DictionaryPair<TValue>> array)
            {
                return;
            }

            string key = Key;
            int index = Array.FindIndex(array.Array, k => string.Equals(k.Key, key, StringComparison.OrdinalIgnoreCase));
            ref DictionaryPair<TValue> pair = ref array.Array[index];

            if (!IsHoveringKey)
            {
                ValueMetadata<TValue> metadata = type.CreateMetadata(
                    new Optional<TValue>(pair.Value),
                    ValueNode,
                    ref Context,
                    ValueMetadataIncludes.Details,
                    out bool metadataIsPopulated
                );

                if (!metadataIsPopulated)
                {
                    IsHoveringKey = true;
                }
                else
                {
                    Builder.Value(Property, metadata, ref Context);
                    MetadataWasPopulated = true;
                    return;
                }
            }

            if (IsHoveringKey && !DictionaryType.KeyType.Equals(StringType.Instance))
            {
                DictionaryKeyMetadataVisitor<TValue> v;
                v.MetadataWasPopulated = false;
                v.Pair = ref pair;
                v.Context = ref Context;
                v.Dictionary = DictionaryNode;
                v.Builder = ref Builder;
                v.Property = Property;

                DictionaryType.KeyType.Visit(ref v);

                MetadataWasPopulated = v.MetadataWasPopulated;
            }
        }
    }

    private ref struct DictionaryKeyMetadataVisitor<TValue> : ITypeVisitor
        where TValue : IEquatable<TValue>
    {
        public bool MetadataWasPopulated;
        public ref DictionaryPair<TValue> Pair;
        public ref FileEvaluationContext Context;
        public ref HoverMarkdownBuilder Builder;
        public DatProperty Property;
        public IDictionarySourceNode Dictionary;
        public void Accept<TKey>(IType<TKey> type) where TKey : IEquatable<TKey>
        {
            if (!Dictionary.TryGetProperty(Pair.Key, out IPropertySourceNode? property))
            {
                return;
            }

            ITypeParser<TKey> parser = type.Parser;
            if (parser is TypeConverterParser<TKey> { CanUseTypeConverterDirectly: true } typeConverterParser)
            {
                ITypeConverter<TKey> converter = typeConverterParser.TypeConverter;
                TypeConverterParseArgs<TKey> parseArgs = new TypeConverterParseArgs<TKey>(type)
                {
                    ValueRange = property.Range,
                    TextAsString = Pair.Key
                };
                if (converter.TryParse(Pair.Key, ref parseArgs, out TKey? parsedArgs))
                {
                    HandledParsedValue(type, new Optional<TKey>(parsedArgs));
                }
            }
            else
            {
                AnySourceNodeProperties props = default;
                props.Range = property.Range;
                props.Index = property.Index;
                props.ChildIndex = property.ChildIndex;
                props.Depth = property.Depth;
                props.FirstCharacterIndex = property.FirstCharacterIndex;
                props.LastCharacterIndex = property.LastCharacterIndex;
                ValueNode fakeNode = ValueNode.Create(Pair.Key, property.KeyIsQuoted, Comment.None, in props);

                TypeParserArgs<TKey> parseArgs = new TypeParserArgs<TKey>
                {
                    ValueNode = fakeNode,
                    ParentNode = Dictionary,
                    Type = type,
                    KeyFilter = LegacyExpansionFilter.Modern,
                    Result = TypeParserResult.Failed
                };

                if (parser.TryParse(ref parseArgs, ref Context, out Optional<TKey> parsedArgs))
                {
                    HandledParsedValue(type, parsedArgs);
                }
            }
        }

        private void HandledParsedValue<TKey>(IType<TKey> type, Optional<TKey> value)
            where TKey : IEquatable<TKey>
        {
            ValueMetadata<TKey> metadata = type.CreateMetadata(
                value,
                null,
                ref Context,
                ValueMetadataIncludes.Details,
                out bool metadataIsPopulated
            );

            if (!metadataIsPopulated)
                return;

            Builder.Value(Property, metadata, ref Context);
            MetadataWasPopulated = true;
        }
    }
}

public readonly struct HoverMarkdownBuilder
{
    private readonly StringBuilder _hov;
    private readonly IPropertySourceNode? _node;

    public HoverMarkdownBuilder(StringBuilder hov, IPropertySourceNode? node)
    {
        _hov = hov;
        _node = node;
    }

    public override string ToString()
    {
        return _hov.ToString();
    }

    public void UnknownProperty(ref FileEvaluationContext ctx)
    {
        _hov.Append(Properties.Resources.Hover_UnknownProperty)
            .Append(": '")
            .Append(_node == null ? ctx.RootBreadcrumbs.ToString(true) : ctx.RootBreadcrumbs.ToString(false, _node.Key))
            .Append('\'');
    }

    public void UnknownValue(DatProperty prop, IType? type, ref FileEvaluationContext ctx, bool hasValue = false)
    {
        _hov.Append("### ").Append(prop.Owner.DisplayName).Append(" → ").Append(prop.Key);
        if (prop.Variable != null
            && prop.Variable.TryEvaluateValue(out Optional<string> variable, ref ctx)
            && variable.HasValue
            && !string.IsNullOrEmpty(variable.Value))
        {
            ReadOnlySpan<char> typeName = prop.Owner.TypeName.GetTypeName();
            _hov.AppendLine().Append('`').Append(typeName).Append('.').Append(variable.Value).Append('`');
        }

        _hov.AppendLine().AppendLine().Append('-', 3).AppendLine().AppendLine();

        if (type != null && type is not NullType)
        {
            _hov.Append("**").Append(type.DisplayName).Append("**").AppendLine().AppendLine()
                .Append('-', 3).AppendLine().AppendLine();
        }

        if (prop.Description != null
            && prop.Description.TryEvaluateValue(out Optional<string> description, ref ctx)
            && description.HasValue
            && !string.IsNullOrEmpty(description.Value)
           )
        {
            _hov.Append(description.Value).AppendLine().AppendLine()
                .Append('-', 3).AppendLine().AppendLine();
        }

        if (prop.Docs != null
            && prop.Docs.TryEvaluateValue(out Optional<string> docsLink, ref ctx)
            && docsLink.HasValue
            && !string.IsNullOrEmpty(docsLink.Value))
        {
            _hov.Append("[").Append(Properties.Resources.Hover_UnturnedDocumentationLinkName).Append("](")
                .Append(docsLink.Value).Append(')').AppendLine();

            if (prop.Version != null && prop.Version.TryEvaluateValue(out Optional<UnturnedVersion> version, ref ctx) && version.HasValue)
            {
                _hov.Append('\\').AppendLine().Append(Properties.Resources.Hover_AddedVersion).Append(" v").Append(version.Value)
                    .AppendLine();
            }

            _hov.AppendLine()
                .Append('-', 3).AppendLine().AppendLine();
        }
        else if (prop.Version != null && prop.Version.TryEvaluateValue(out Optional<UnturnedVersion> version, ref ctx) && version.HasValue)
        {
            _hov.Append('\\').AppendLine().Append(Properties.Resources.Hover_AddedVersion).Append(" v").Append(version.Value)
                .AppendLine().AppendLine().Append('-', 3).AppendLine().AppendLine();
        }

        if (hasValue)
            return;
        _hov.Append(Properties.Resources.Hover_InvalidValue);
    }

    public void Value<TValue>(DatProperty prop, ValueMetadata<TValue> result, ref FileEvaluationContext ctx)
        where TValue : IEquatable<TValue>
    {
        _hov.Append("### ");
        if (result.IsDeprecated)
            _hov.Append("~~");
        _hov.Append(result.DisplayName);
        if (result.IsDeprecated)
            _hov.Append("~~");

        if (!result.CorrespondingType.IsNull)
        {
            _hov.Append(" → ").Append(QualifiedType.ExtractTypeName(result.CorrespondingType.Type));
        }

        if (!string.IsNullOrEmpty(result.Variable))
        {
            _hov.AppendLine().Append('`');
            if (!result.DeclaringType.IsNull)
            {
                _hov.Append(QualifiedType.ExtractTypeName(result.DeclaringType)).Append('.');
            }

            _hov.Append(result.Variable).Append('`');
        }
        else if (!result.DeclaringType.IsNull)
        {
            _hov.AppendLine().Append('`').Append(QualifiedType.ExtractTypeName(result.DeclaringType)).Append('`');
        }

        _hov.AppendLine().AppendLine().Append('-', 3).AppendLine().AppendLine();

        if (!string.IsNullOrEmpty(result.Description))
        {
            _hov.Append(result.Description).AppendLine().AppendLine()
                .Append('-', 3).AppendLine().AppendLine();
        }

        if (!string.IsNullOrEmpty(result.LinkUri))
        {
            _hov.Append("[").Append(result.LinkName ?? Properties.Resources.Hover_UnturnedDocumentationLinkName).Append("](")
                .Append(result.LinkUri).Append(')').AppendLine();

            if (prop.Version != null && prop.Version.TryEvaluateValue(out Optional<UnturnedVersion> version, ref ctx) && version.HasValue)
            {
                _hov.Append('\\').AppendLine().Append(Properties.Resources.Hover_AddedVersion).Append(" v").Append(version.Value)
                    .AppendLine();
            }

            _hov.AppendLine()
                .Append('-', 3).AppendLine().AppendLine();
        }
        else if (prop.Version != null && prop.Version.TryEvaluateValue(out Optional<UnturnedVersion> version, ref ctx) && version.HasValue)
        {
            _hov.Append('\\').AppendLine().Append(Properties.Resources.Hover_AddedVersion).Append(" v").Append(version.Value)
                .AppendLine().AppendLine().Append('-', 3).AppendLine().AppendLine();
        }
    }

    public void Property<TValue>(DatProperty prop, ref FileEvaluationContext ctx, IType? type, Optional<TValue> value, bool hasValue)
        where TValue : IEquatable<TValue>
    {
        UnknownValue(prop, type, ref ctx, hasValue);
        if (!hasValue)
            return;

        if (!value.HasValue)
        {
            _hov.Append(Properties.Resources.Hover_ValueTitle).Append(": **null**");
            return;
        }

        string? str;
        if (typeof(TValue) == typeof(string))
        {
            str = Unsafe.As<TValue, string>(ref Unsafe.AsRef(in value.Value));
        }
        else if (TypeConverters.TryGet<TValue>() is { } tc)
        {
            TypeConverterFormatArgs args = TypeConverterFormatArgs.Default;
            str = tc.Format(value.Value, ref args);
        }
        else
        {
            switch (_node?.Value)
            {
                case IListSourceNode list:
                    _hov.Append(Properties.Resources.Hover_ListTitle).Append(": [ n = ").Append(list.Count).Append(" ]");
                    break;
                case IDictionarySourceNode dict:
                    _hov.Append(Properties.Resources.Hover_DictionaryTitle).Append(": { n = ").Append(dict.Count).Append(" }");
                    break;
            }

            return;
        }

        // todo: better escaping
        if (str.IndexOf('\n') >= 0)
        {
            _hov.AppendLine(Properties.Resources.Hover_ValueTitle).AppendLine(str);
        }
        else
        {
            _hov.Append(Properties.Resources.Hover_ValueTitle).Append(": `").Append(str).Append('`');
        }
    }
}