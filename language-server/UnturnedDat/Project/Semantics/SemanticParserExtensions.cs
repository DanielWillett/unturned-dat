using System;
using System.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Project.Semantics;

/// <summary>
/// Extensions for semantic type parsers.
/// </summary>
internal static class SemanticParserExtensions
{
    extension<T>(ITypeParser<T> parser)
        where T : IEquatable<T>
    {
        /// <summary>
        /// Create a <see cref="FileModelValue"/> object from a type parsed, optionally calling <see cref="ISemanticTypeParser{T}.TryParseSemantic"/> if needed.
        /// </summary>
        public FileModelValue TryParseSemantic(ref TypeParserArgs<T> args, ref FileEvaluationContext ctx)
        {
            return parser.TryParseSemantic(ref args, ref ctx, out _);
        }
        
        /// <summary>
        /// Create a <see cref="FileModelValue"/> object from a type parsed, optionally calling <see cref="ISemanticTypeParser{T}.TryParseSemantic"/> if needed.
        /// </summary>
        public FileModelValue TryParseSemantic(ref TypeParserArgs<T> args, ref FileEvaluationContext ctx, out Optional<T> value)
        {
            if (parser is ISemanticTypeParser<T> semanticTypeParser)
            {
                return semanticTypeParser.TryParseSemantic(ref args, ref ctx, out value);
            }

            FileModelNonSemanticValue nonSemanticValue;
            if (parser.TryParse(ref args, ref ctx, out value))
            {
                nonSemanticValue = new FileModelNonSemanticValue
                {
                    Type = args.Type,
                    Value = args.Type.CreateValue(value),
                    Result = args.Result == TypeParserResult.Failed ? TypeParserResult.Successful : args.Result,
                    ValueNode = args.ValueNode,
                    IsIncluded = args.Result == TypeParserResult.Successful,
                    Location = ctx.PropertyContext
                };
            }
            else
            {
                nonSemanticValue = new FileModelNonSemanticValue
                {
                    Type = args.Type,
                    Result = args.Result == TypeParserResult.Successful ? TypeParserResult.Failed : args.Result,
                    ValueNode = null,
                    Value = null,
                    IsIncluded = false,
                    Location = ctx.PropertyContext
                };
            }

            return nonSemanticValue;
        }

        /// <summary>
        /// Create a <see cref="FileModelValue"/> object from a type parsed, optionally calling <see cref="ISemanticTypeParser{T}.TryParseSemantic"/> if needed and <paramref name="useSemanticParser"/> is <see langword="true"/>.
        /// </summary>
        [DebuggerStepThrough]
        public bool TryParseSemanticOptional(ref TypeParserArgs<T> args, ref FileEvaluationContext ctx, out Optional<T> value, bool useSemanticParser, out FileModelValue? model)
        {
            if (useSemanticParser && parser is ISemanticTypeParser<T> semanticTypeParser)
            {
                model = semanticTypeParser.TryParseSemantic(ref args, ref ctx, out value);
                return model.Result == TypeParserResult.Successful;
            }

            bool tryParseResult = parser.TryParse(ref args, ref ctx, out value);
            if (tryParseResult)
            {
                model = useSemanticParser ? new FileModelNonSemanticValue
                {
                    Type = args.Type,
                    Value = args.Type.CreateValue(value),
                    Result = args.Result == TypeParserResult.Failed ? TypeParserResult.Successful : args.Result,
                    ValueNode = args.ValueNode,
                    IsIncluded = args.Result == TypeParserResult.Successful,
                    Location = ctx.PropertyContext
                } : null;
            }
            else
            {
                model = useSemanticParser ? new FileModelNonSemanticValue
                {
                    Type = args.Type,
                    Result = args.Result == TypeParserResult.Successful ? TypeParserResult.Failed : args.Result,
                    ValueNode = null,
                    Value = null,
                    IsIncluded = false,
                    Location = ctx.PropertyContext
                } : null;
            }

            return tryParseResult;
        }
    }
}