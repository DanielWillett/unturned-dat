using System.Threading;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Properties;

namespace UnturnedDat.Data.Analyzers;

/// <summary>
/// An analyzer that reports diagnostics from a file.
/// </summary>
public interface ISemanticAnalyzer
{
    /// <summary>
    /// The context required for this analyzer to be ran. <see cref="SpecPropertyContext.Unspecified"/> to target all files.
    /// </summary>
    SpecPropertyContext Context { get; } 
    
    /// <summary>
    /// Report diagnostics for a file.
    /// </summary>
    /// <remarks>It's safe to assume thie file's <see cref="ISourceFile.TreeSync"/> and the model's <see cref="FileModel"/> is locked already.</remarks>
    void Analyze(FileModel model, IDiagnosticSink diagnosticSink, CancellationToken token = default);
}

/// <summary>
/// A <see cref="ISemanticAnalyzer"/> implementation that provides a required base type for files.
/// </summary>
public interface ISemanticAnalyzerWithBaseType : ISemanticAnalyzer
{
    /// <summary>
    /// The base type this file's type must be assignable to.
    /// </summary>
    QualifiedType BaseType { get; }
}