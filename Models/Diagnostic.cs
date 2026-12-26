using Interpreter.Engine.Models;

namespace Parser.Models;

/// <summary>
/// Severity of a parser diagnostic. Maps 1:1 to Monaco's marker severity
/// levels (Error = 8, Warning = 4, Info = 2) so the Editor can push these
/// straight into monaco.editor.setModelMarkers.
/// </summary>
public enum DiagnosticSeverity
{
    /// <summary>Hint / informational — not an error, often stylistic.</summary>
    Info = 1,
    /// <summary>Soft problem — parser continues, simulation may still run.</summary>
    Warning = 2,
    /// <summary>Hard problem — parser typically bailed.</summary>
    Error = 3
}

/// <summary>
/// A single structured parser diagnostic. Precise <c>(line, startCol, endCol)</c>
/// coordinates are 1-based so Monaco markers can be built without offset
/// arithmetic. <see cref="Code"/> is a short machine-readable identifier
/// (e.g. "VHD0012") the UI can show in tooltips.
/// </summary>
public sealed record Diagnostic
{
    /// <summary>Severity bucket — drives Monaco marker colour + list grouping.</summary>
    public DiagnosticSeverity Severity { get; init; }

    /// <summary>1-based line number in the source file.</summary>
    public int Line { get; init; }

    /// <summary>The file <see cref="Line"/> is in when it is not the parsed text itself (G82: an elaborated design's child); null otherwise.</summary>
    public string? File { get; init; }

    /// <summary>1-based starting column (inclusive).</summary>
    public int StartColumn { get; init; }

    /// <summary>1-based ending column (exclusive). When unknown, equal to StartColumn + 1.</summary>
    public int EndColumn { get; init; }

    /// <summary>Short identifier for the rule/error (e.g. "VHD0001", "SEMICOLON-MISSING").</summary>
    public string Code { get; init; } = string.Empty;

    /// <summary>Human-readable message, typically a single sentence.</summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>
    /// The name the diagnostic is about, as written (the unit of a <c>use</c> clause that names none, M18), so a host can add
    /// what it knows about it (<c>Kmila.Frontend.UnitHints</c>); null when the message is not about one name.
    /// </summary>
    public string? Subject { get; init; }

    /// <summary>
    /// The construct is not VHDL that GHDL accepts, but Kmila executed it as the message says
    /// (rule 26, v3.2.5 I): a warning while simulating, an error for the strict validator
    /// (<c>kmila check</c>, see <see cref="AsValidated"/>).
    /// </summary>
    public bool GhdlRejects { get; init; }

    /// <summary>This diagnostic as the strict validator reports it: a form GHDL rejects is an error.</summary>
    public Diagnostic AsValidated() => GhdlRejects ? this with { Severity = DiagnosticSeverity.Error } : this;

    /// <summary>
    /// Convenience factory from a <see cref="ParserException"/> — preserves
    /// line + column + message so the existing throw-sites propagate cleanly
    /// into the structured diagnostic stream.
    /// </summary>
    public static Diagnostic FromException(ParserException ex) =>
        Error(ex.Line, ex.Column, ex.Context?.Length ?? 1, ex.ErrorCode?.ToString() ?? "PARSE-ERROR", ex.Reason.Length > 0 ? ex.Reason : ex.Message)
            with { File = ex.File, PositionKnown = ex.Line > 0 };

    /// <summary>An error diagnostic at a 1-based position (unknown parts default to 1).</summary>
    private static Diagnostic Error(int line, int column, int width, string code, string message) => new()
    {
        Severity    = DiagnosticSeverity.Error,
        Line        = Math.Max(1, line),
        StartColumn = Math.Max(1, column),
        EndColumn   = Math.Max(1, column) + Math.Max(1, width),
        Code        = code,
        Message     = message
    };

    /// <summary>
    /// Source-aware overload. The tokenizer reports <c>Token.Col</c> as a
    /// per-line token index, not a character offset, so the bare
    /// <see cref="FromException(ParserException)"/> can land Monaco markers
    /// on whitespace or unrelated tokens. When the full file content is
    /// available, this overload locates <see cref="ParserException.Context"/>
    /// inside the offending source line and rewrites StartColumn / EndColumn
    /// to the real character range. Falls back to the bare overload when
    /// content is missing, the line is out of range, or the context value
    /// can't be found.
    /// </summary>
    public static Diagnostic FromException(ParserException ex, string? fileContent) =>
        Placed(FromException(ex), ex, ex.File, fileContent);

    /// <summary>
    /// <paramref name="basic"/> with its column on <see cref="ISourcePosition.Context"/> in the
    /// offending source line, when the content, the line and the text are all known; unchanged
    /// otherwise. A position in another file (G82) cannot be placed in this content.
    /// </summary>
    private static Diagnostic Placed(Diagnostic basic, ISourcePosition pos, string? file, string? fileContent) =>
        file is not null || pos.Line <= 0 ? basic : basic.OnText(pos.Context, fileContent);

    /// <summary>
    /// This diagnostic with its column range on the first <paramref name="text"/> of its line in
    /// <paramref name="fileContent"/>; unchanged when the content, the line or the text is unknown
    /// or not found (the column then stays as given).
    /// </summary>
    public Diagnostic OnText(string? text, string? fileContent)
    {
        if (string.IsNullOrEmpty(fileContent) || string.IsNullOrEmpty(text) || !PositionKnown) return this;
        var lines = fileContent.Replace("\r\n", "\n").Split('\n');
        if (Line - 1 >= lines.Length) return this;
        int idx = lines[Line - 1].IndexOf(text, StringComparison.Ordinal);
        return idx < 0 ? this : this with { StartColumn = idx + 1, EndColumn = idx + 1 + text.Length };
    }

    /// <summary>
    /// Diagnostic for any analysis failure. A <see cref="ParserException"/>
    /// goes through the source-aware overload (its column is placed on the
    /// offending name); any other <see cref="ISourcePosition"/> keeps its
    /// line and column; anything else lands on line 1. When the offending
    /// token is unknown the range is 6 columns wide (Monaco draws nothing for
    /// an empty range).
    /// </summary>
    /// <param name="ex">The failure.</param>
    /// <param name="fileContent">Analyzed source, used to place the column precisely.</param>
    /// <param name="code">Code for failures that are not a <see cref="ParserException"/> (which keeps its own code, or PARSE-ERROR).</param>
    public static Diagnostic FromAnyException(Exception ex, string? fileContent, string code) => ex switch
    {
        ParserException pex => FromException(pex, fileContent),
        ISourcePosition pos => Placed(Error(pos.Line, pos.Column, pos.Context?.Length ?? 6, code, ex.Message) with { PositionKnown = pos.Line > 0, File = (pos as IRelocatable<object>)?.File }, pos, (pos as IRelocatable<object>)?.File, fileContent),
        // No position: the marker goes on line 1 (an editor needs one) and the text says it is unknown.
        _                   => Error(1, 1, 6, code, ex.Message) with { PositionKnown = false },
    };

    /// <summary>
    /// A failure as the user reads it (v3.2.4 J): an analysis error with its position
    /// (<see cref="Format"/>, the column placed with <paramref name="fileContent"/> when given),
    /// anything else by its message.
    /// </summary>
    public static string Describe(Exception ex, string file, string? fileContent = null) =>
        ex is ISourcePosition ? FromAnyException(ex, fileContent, "ERROR").Format(file) : ex.Message;

    /// <summary>
    /// False when the failure carried no position: <see cref="Line"/> is 1 only so an editor can
    /// draw it, and <see cref="Format"/> leaves the position out instead of citing line 1.
    /// </summary>
    public bool PositionKnown { get; init; } = true;

    /// <summary>
    /// The diagnostic as <c>kmila check</c> and GHDL write it (v3.2.4 J1):
    /// <c>file:line:col: error [code]: reason</c> — <c>file: error [code]: reason</c> when the
    /// position is unknown. <paramref name="file"/> is the analysed file; the diagnostic's own
    /// <see cref="File"/> (another file, G82) takes precedence.
    /// </summary>
    public string Format(string file)
    {
        string severity = Severity switch
        {
            DiagnosticSeverity.Error => "error",
            DiagnosticSeverity.Warning => "warning",
            _ => "info",
        };
        string name = System.IO.Path.GetFileName(File ?? file);
        string where = PositionKnown ? $"{name}:{Line}:{StartColumn}" : name;
        string code = string.IsNullOrEmpty(Code) ? "" : $" [{Code}]";
        return $"{where}: {severity}{code}: {Message}";
    }
}
