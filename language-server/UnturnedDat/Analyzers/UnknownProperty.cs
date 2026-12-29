using System.Collections.Immutable;
using System.Threading;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Analyzers;

/// <summary>
/// Analyzer that reports unknown properties in files.
/// </summary>
public sealed class UnknownProperty : ISemanticAnalyzer
{
    public SpecPropertyContext Context => SpecPropertyContext.Unspecified;

    public void Analyze(FileModel model, IDiagnosticSink diagnosticSink, CancellationToken token = default)
    {
        ImmutableDictionary<IPropertySourceNode, OneOrMore<FileModelProperty>> map = model.GetPropertyMap();

        ISourceFile file = model.SourceFile;
        RootLevelPropertyEnumerator enumerator = new RootLevelPropertyEnumerator(file);

        while (enumerator.MoveNext())
        {
            IPropertySourceNode node = enumerator.Current;
            if (map.ContainsKey(node))
                continue;

            diagnosticSink.AcceptDiagnostic(new DatDiagnosticMessage
            {
                Range = node.ValueKind == SourceValueType.Value ? node.GetFullRange() : node.Range,
                Diagnostic = DatDiagnostics.UNT1025,
                Message = string.Format(DiagnosticResources.UNT1025, node.Key),
                File = file
            });
        }
    }
}