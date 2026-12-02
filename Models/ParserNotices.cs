namespace Parser.Models;

/// <summary>
/// Where the parser reports a form GHDL rejects that it reads anyway (rule 26, v3.2.5 I):
/// the parser does not know the analysis' diagnostic log, so it raises the notice and the
/// log of the analysis that runs it (<c>Interpreter.Services.SkipDiagnosticLog</c>) listens.
/// </summary>
public static class ParserNotices
{
    /// <summary>
    /// A form GHDL rejects: its code, the text it is about (to place the column), what GHDL
    /// says, how Kmila reads it, and its 1-based line.
    /// </summary>
    public static event Action<string, string, string, string, int>? NonConforming;

    /// <summary>Raises <see cref="NonConforming"/>.</summary>
    public static void Report(string code, string subject, string ghdl, string executedAs, int line) =>
        NonConforming?.Invoke(code, subject, ghdl, executedAs, line);
}
