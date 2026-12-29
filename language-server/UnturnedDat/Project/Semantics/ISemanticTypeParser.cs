using System;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Project.Semantics;

/// <summary>
/// A special type parser that returns extra semantic information about the value being read.
/// </summary>
/// <typeparam name="T"></typeparam>
public interface ISemanticTypeParser<T> : ITypeParser<T>
    where T : IEquatable<T>
{
    /// <summary>
    /// Creates a semantic model for the parsed value.
    /// </summary>
    /// <param name="args">Other arguments passed to all parsers.</param>
    /// <param name="ctx">Workspace context.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>A value that represents the semantic structure of the value, depsite the structure used to define it.</returns>
    FileModelValue TryParseSemantic(ref TypeParserArgs<T> args, ref FileEvaluationContext ctx, out Optional<T> value);
}