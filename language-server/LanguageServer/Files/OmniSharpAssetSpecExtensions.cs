using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Net;
using UnturnedDat.Data;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace UnturnedDat.LanguageServer.Files;

public static class OmniSharpAssetSpecExtensions
{
    public static FilePosition ToFilePosition(this Position position)
    {
        return new FilePosition(position.Line + 1, position.Character + 1);
    }

    public static Position ToPosition(this FilePosition position)
    {
        return new Position(position.Line - 1, position.Character - 1);
    }

    public static FileRange ToFileRange(this Range range)
    {
        return new FileRange(range.Start.Line + 1, range.Start.Character + 1, range.End.Line + 1, range.End.Character + 1);
    }

    public static Range ToRange(this FileRange range)
    {
        return new Range(range.Start.Line - 1, range.Start.Character - 1, range.End.Line - 1, range.End.Character);
    }

    public static SymbolKind GetSymbolKind(this IType type)
    {
        SymbolKindVisitor v;
        v.Kind = SymbolKind.Class;
        type.Visit(ref v);
        return v.Kind;
    }

    public static FileRange ToFileRange(this PropertyNodeSpan span, OpenedFile file)
    {
        IPropertySourceNode? pn = span.PropertyNode;
        if (pn == null)
            throw new ArgumentException("Node not assigned.", nameof(span));

        int firstIndex = pn.FirstCharacterIndex + (pn.KeyIsQuoted ? 1 : 0);
        int startIndex = firstIndex + span.StartIndex;
        int finalIndex = firstIndex + span.EndIndex;

        FilePosition startPos = file.GetPosition(startIndex, false);
        FilePosition finalPos = file.GetPosition(finalIndex, false);

        return new FileRange(startPos.Line, startPos.Character, finalPos.Line, finalPos.Character);
    }

    private struct SymbolKindVisitor : ITypeVisitor
    {
        public SymbolKind Kind;
        public void Accept<TValue>(IType<TValue> type)
            where TValue : IEquatable<TValue>
        {
            if (typeof(TValue) == typeof(string))
            {
                Kind = SymbolKind.String;
            }
            else if (typeof(TValue).IsPrimitive)
            {
                if (typeof(TValue) == typeof(sbyte)
                    || typeof(TValue) == typeof(byte)
                    || typeof(TValue) == typeof(short)
                    || typeof(TValue) == typeof(ushort)
                    || typeof(TValue) == typeof(int)
                    || typeof(TValue) == typeof(uint)
                    || typeof(TValue) == typeof(long)
                    || typeof(TValue) == typeof(ulong)
                    || typeof(TValue) == typeof(float)
                    || typeof(TValue) == typeof(double)
                    || typeof(TValue) == typeof(nint)
                    || typeof(TValue) == typeof(nuint)
                    )
                {
                    Kind = SymbolKind.Number;
                }
                else if (typeof(TValue) == typeof(char))
                {
                    Kind = SymbolKind.String;
                }
                else if (typeof(TValue) == typeof(bool))
                {
                    Kind = SymbolKind.Boolean;
                }
                else
                {
                    Kind = SymbolKind.Struct;
                }
            }
            else if (typeof(TValue).IsValueType)
            {
                if (typeof(TValue) == typeof(decimal))
                {
                    Kind = SymbolKind.Number;
                }
                if (typeof(TValue) == typeof(QualifiedType) || typeof(TValue) == typeof(QualifiedOrAliasedType))
                {
                    Kind = SymbolKind.Class;
                }
                else if (typeof(TValue).IsGenericType && typeof(TValue).GetGenericTypeDefinition() == typeof(EquatableArray<>))
                {
                    Kind = SymbolKind.Array;
                }
                else
                {
                    Kind = SymbolKind.Struct;
                }
            }
            else if (typeof(DatEnumValue).IsAssignableFrom(typeof(TValue)))
            {
                Kind = SymbolKind.Enum;
            }
            else if (typeof(TValue) == typeof(Type))
            {
                Kind = SymbolKind.Class;
            }
            else
            {
                Kind = SymbolKind.Object;
            }
        }
    }

    public static CompletionItemKind ToCompletionItemKind(this SymbolKind symbolKind)
    {
        return symbolKind switch
        {
            SymbolKind.String => CompletionItemKind.Value,
            SymbolKind.Number => CompletionItemKind.Value,
            SymbolKind.Boolean => CompletionItemKind.Keyword,
            SymbolKind.Struct => CompletionItemKind.Struct,
            SymbolKind.Class => CompletionItemKind.Class,
            SymbolKind.Array => CompletionItemKind.Value,
            SymbolKind.Enum => CompletionItemKind.EnumMember,
            SymbolKind.EnumMember => CompletionItemKind.EnumMember,
            SymbolKind.Object => CompletionItemKind.Class,
            SymbolKind.File => CompletionItemKind.File,
            SymbolKind.Module => CompletionItemKind.Module,
            SymbolKind.Namespace => CompletionItemKind.Module,
            SymbolKind.Package => CompletionItemKind.Module,
            SymbolKind.Method => CompletionItemKind.Method,
            SymbolKind.Property => CompletionItemKind.Property,
            SymbolKind.Field => CompletionItemKind.Field,
            SymbolKind.Constructor => CompletionItemKind.Constructor,
            SymbolKind.Interface => CompletionItemKind.Interface,
            SymbolKind.Function => CompletionItemKind.Function,
            SymbolKind.Variable => CompletionItemKind.Variable,
            SymbolKind.Constant => CompletionItemKind.Constant,
            SymbolKind.Key => CompletionItemKind.Keyword,
            SymbolKind.Null => CompletionItemKind.Keyword,
            _ => CompletionItemKind.Value
        };
    }
}