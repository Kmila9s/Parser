namespace Parser.Models;

/// <summary>
/// Where the parser reports a form GHDL rejects that it reads anyway (rule 26, v3.2.5 I):
/// the parser does not know the analysis' diagnostic log, so it hands the notice to the sink of
/// the current analysis (<see cref="Services.ParserContext.Notices"/>, v3.2.7 C1), which the log
/// of the load that runs it (<c>Interpreter.Services.SkipDiagnosticLog</c>) provides.
/// </summary>
public static class ParserNotices
{
    /// <summary>
    /// Reports a form GHDL rejects: its code, the text it is about (to place the column), what GHDL
    /// says, how Kmila reads it, and its 1-based line.
    /// </summary>
    public static void Report(string code, string subject, string ghdl, string executedAs, int line) =>
        Services.ParserContext.Current.Notices?.Invoke(code, subject, ghdl, executedAs, line);
}
