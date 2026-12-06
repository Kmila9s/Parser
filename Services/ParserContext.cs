namespace Parser.Services;

/// <summary>
/// What one analysis of the parser reports to (v3.2.7 C1): the sink of the forms GHDL rejects that the
/// tokenizer reads anyway (<see cref="Models.ParserNotices"/>). The design context of the load that runs the
/// parser owns one and makes it <see cref="Current"/> while it is current, so two analyses never mix notices.
/// </summary>
/// <remarks>
/// A scope per async flow, like the interpreter's design context (plan v3.2.7, «C1, diseño»): outside
/// every scope a flow gets a context of its own, whose notices nobody reads.
/// </remarks>
public sealed class ParserContext
{
    private static readonly AsyncLocal<ParserContext?> s_current = new();

    /// <summary>A context whose notices go to <paramref name="notices"/> (null: nobody reads them).</summary>
    public ParserContext(Action<string, string, string, string, int>? notices = null) => Notices = notices;

    /// <summary>The context of the analysis this code belongs to; outside every scope, one of the calling flow.</summary>
    public static ParserContext Current
    {
        get
        {
            var context = s_current.Value;
            if (context is null) s_current.Value = context = new ParserContext();
            return context;
        }
    }

    /// <summary>
    /// Where a form GHDL rejects goes: its code, the text it is about (to place the column), what GHDL says,
    /// how Kmila reads it, and its 1-based line.
    /// </summary>
    public Action<string, string, string, string, int>? Notices { get; }

    /// <summary>The type names the imported libraries declare (the «did you mean» hints read them).</summary>
    public UserTypeRegistry Types { get; } = new();

    /// <summary>The analysis' parse counters (<see cref="ParseProfile"/>).</summary>
    public ParseProfile.Counters Profile { get; } = new();

    /// <summary>Makes this context <see cref="Current"/> until the returned scope is disposed (the previous one comes back).</summary>
    public Scope Enter()
    {
        var previous = s_current.Value;
        s_current.Value = this;
        return new Scope(previous);
    }

    /// <summary>Restores the context that was current before <see cref="Enter"/>.</summary>
    public readonly struct Scope(ParserContext? previous) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose() => s_current.Value = previous;
    }
}
