namespace Parser.Services;

/// <summary>
/// What one analysis of the parser reports to and counts in (v3.2.7 C1): the sink of the forms GHDL rejects that the
/// tokenizer reads anyway, the type names the imported libraries declare and the parse counters. The design context of
/// the load that runs the parser owns one, and passes it to what it parses (v3.2.7 C3c1: a parameter, never read from
/// the thread or the flow), so two analyses never mix notices, types or counters.
/// </summary>
public sealed class ParserContext
{
    /// <summary>A context whose notices go to <paramref name="notices"/> (null: nobody reads them).</summary>
    public ParserContext(Action<string, string, string, string, int>? notices = null) => Notices = notices;

    /// <summary>
    /// Where a form GHDL rejects goes: its code, the text it is about (to place the column), what GHDL says,
    /// how Kmila reads it, and its 1-based line.
    /// </summary>
    public Action<string, string, string, string, int>? Notices { get; }

    /// <summary>
    /// Reports a form GHDL rejects that the parser reads anyway (rule 26, v3.2.5 I): its code, the text it is about,
    /// what GHDL says, how Kmila reads it, and its 1-based line. The parser does not know the analysis' diagnostic
    /// log; the load that runs it gives the sink (<c>Interpreter.Services.SkipDiagnosticLog</c>).
    /// </summary>
    public void Report(string code, string subject, string ghdl, string executedAs, int line) =>
        Notices?.Invoke(code, subject, ghdl, executedAs, line);

    /// <summary>The type names the imported libraries declare (the «did you mean» hints read them).</summary>
    public UserTypeRegistry Types { get; } = new();

    /// <summary>The analysis' parse counters (<see cref="ParseProfile"/>).</summary>
    public ParseProfile.Counters Profile { get; } = new();
}
