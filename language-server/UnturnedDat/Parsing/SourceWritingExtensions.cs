using System;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Parsing;

public static class SourceWritingExtensions
{
    extension(IValue value)
    {
        /// <inheritdoc cref="SourceWritingExtensions.TryCreateSourceNode(IValue,PropertyResolutionContext,out IAnyValueSourceNode?)"/>
        public bool TryCreateSourceNode([NotNullWhen(true)] out IAnyValueSourceNode? node, out SourceNodeWritableFormat format)
        {
            return value.TryCreateSourceNode(PropertyResolutionContext.Modern, out node, out format);
        }

        /// <summary>
        /// If implemented by the value's type, creates a source node that could be written back to a source file.
        /// </summary>
        /// <param name="preferredContext">Specifies which style of value should be used for structured values that support both. For example you can specify 'legacy' for blueprints to get the old format.</param>
        /// <param name="node">A node with invalid source info that could be copied into a source file.</param>
        /// <param name="format">Specifies how the returned node should be used.</param>
        /// <returns>Whether or not the value could be converted. Null values will return <see langword="false"/>.</returns>
        public bool TryCreateSourceNode(PropertyResolutionContext preferredContext, [NotNullWhen(true)] out IAnyValueSourceNode? node, out SourceNodeWritableFormat format)
        {
            TryCreateSourceNodeValueVisitor v;
            v.Node = null;
            v.Format = SourceNodeWritableFormat.Value;

            value.VisitConcreteValueUnsafe(ref v);

            format = v.Format;

            if (v.Node != null)
            {
                node = v.Node;
                return true;
            }

            node = null;
            return false;
        }
    }

    private struct TryCreateSourceNodeValueVisitor : IValueVisitor
    {
        public IAnyValueSourceNode? Node;
        public SourceNodeWritableFormat Format;

        public void Accept<TValue>(IType<TValue> type, Optional<TValue> value)
            where TValue : IEquatable<TValue>
        {
            if (!value.HasValue)
                return;

            AnySourceNodeProperties nodeProps = new AnySourceNodeProperties
            {
                Depth = -1,
                Index = -1,
                ChildIndex = -1,
                FirstCharacterIndex = -1,
                LastCharacterIndex = -1,
                Range = default
            };

            if (type is ISourceWritableType<TValue> sourceWritable)
            {
                Node = sourceWritable.CreateValueNode(value.Value, in nodeProps, out Format);
            }
            else if (type.Parser is TypeConverterParser<TValue> { CanUseTypeConverterDirectly: true } parser)
            {
                ITypeConverter<TValue> tc = parser.TypeConverter;
                TypeConverterFormatArgs args = new TypeConverterFormatArgs();
                string v = tc.Format(value.Value, ref args);

                string escaped = v;
                StringHelper.EscapeValue(ref escaped);
                Node = ValueNode.Create(escaped, (object)v != escaped, Comment.None, in nodeProps);
            }
        }
    }
}

/// <summary>
/// Specifies how the returned node should be used.
/// </summary>
public enum SourceNodeWritableFormat
{
    /// <summary>
    /// Values returned can be used directly in properties or lists.
    /// </summary>
    Value,

    /// <summary>
    /// The value returned is a dictionary which contains a set of properties that should go at the same level at the original property. This i This doesn't really work on lists but 
    /// </summary>
    ParentDictionary
}