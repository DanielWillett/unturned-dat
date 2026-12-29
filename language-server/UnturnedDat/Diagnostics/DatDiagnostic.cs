using UnturnedDat.Data.Files;

namespace UnturnedDat.Data.Diagnostics;

public record struct DatDiagnostic
{
    public string ErrorId;
    public DatDiagnosticSeverity Severity;

    public DatDiagnostic(string errorId, DatDiagnosticSeverity severity)
    {
        ErrorId = errorId;
        Severity = severity;
    }
}

public enum DatDiagnosticSeverity
{
    Error = 1,
    Warning = 2,
    Information = 3,
    Hint = 4
}

public record struct DatDiagnosticMessage
{
    public required DatDiagnostic Diagnostic;
    public required FileRange Range;
    public string Message;
    public ISourceFile? File;
}