namespace UnturnedDat.Data.Diagnostics;

public interface IDiagnosticSink
{
    void AcceptDiagnostic(in DatDiagnosticMessage diagnostic);
}
