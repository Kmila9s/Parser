using System.Diagnostics;

namespace Parser.Services;

/// <summary>
/// F-G-08 pass 5 (2026-07-22): lightweight per-analysis counters for the three
/// parse-side hot paths surfaced by the pass-4 probe. Populated in-place
/// by <c>ExpressionCompiler.Compile</c> (Interpreter, v3.2.2; before, the <c>Operation</c> constructor), <c>Tokenizer.EvaluateToken</c>
/// (Parser), and <c>Architecture.SyntetizeAssingations</c> (Interpreter).
/// Emitted by <c>HeadlessSimulator</c> when the <c>KMILA_PARSE_PROFILE</c>
/// env var is set. Off by default — the <c>Record*</c> methods early-return
/// in the hot path when disabled, so cost is one bool read per call site.
/// </summary>
/// <remarks>
/// Lives in Parser because Parser.Repositories.Tokenizer is the deepest
/// consumer, and Parser sits below Interpreter in the dependency graph
/// (Interpreter references Parser, not vice versa). Non-parse callers in
/// Interpreter reach it through the same <c>Parser.Services</c> namespace.
/// </remarks>
public static class ParseProfile
{
    /// <summary>True if <c>KMILA_PARSE_PROFILE=1</c> was set at process start.</summary>
    public static readonly bool Enabled =
        Environment.GetEnvironmentVariable("KMILA_PARSE_PROFILE") == "1";

    /// <summary>
    /// The counters of one analysis (v3.2.7 C1: they live in its <see cref="ParserContext"/>, so two loads
    /// never count into each other), updated with Interlocked: a load's parse and its run may count from
    /// different threads.
    /// </summary>
    public sealed class Counters
    {
        internal long ExpressionCompileCount, ExpressionCompileTicks;
        // Always counted (not gated on Enabled): the guard that a simulation compiles
        // nothing once elaborated (v3.2.2) reads it in every test run.
        internal long CompileCount;
        internal long TokenizerEvaluateTokenCount, TokenizerEvaluateTokenTicks;
        internal long SyntetizeAssignationsCount, SyntetizeAssignationsTicks;
    }

    private static Counters Current => ParserContext.Current.Profile;

    /// <summary>Number of expression compilations recorded in the current analysis.</summary>
    public static long ExpressionCompileCount => Interlocked.Read(ref Current.ExpressionCompileCount);
    /// <summary>Total time spent compiling expressions, in milliseconds.</summary>
    public static long ExpressionCompileMs => TicksToMs(Interlocked.Read(ref Current.ExpressionCompileTicks));
    /// <summary>Number of tokenizer EvaluateToken calls recorded.</summary>
    public static long TokenizerEvaluateTokenCount => Interlocked.Read(ref Current.TokenizerEvaluateTokenCount);
    /// <summary>Total time spent in tokenizer EvaluateToken, in milliseconds.</summary>
    public static long TokenizerEvaluateTokenMs => TicksToMs(Interlocked.Read(ref Current.TokenizerEvaluateTokenTicks));
    /// <summary>Number of SyntetizeAssignations calls recorded.</summary>
    public static long SyntetizeAssignationsCount => Interlocked.Read(ref Current.SyntetizeAssignationsCount);
    /// <summary>Total time spent in SyntetizeAssignations, in milliseconds.</summary>
    public static long SyntetizeAssignationsMs => TicksToMs(Interlocked.Read(ref Current.SyntetizeAssignationsTicks));

    /// <summary>
    /// Number of times VHDL text was compiled (an expression, a time expression,
    /// a case choice…) in the current analysis (its load and the runs of its design). Counted always:
    /// a simulation must compile nothing once elaborated (v3.2.2, compile once).
    /// </summary>
    public static long CompileCount => Interlocked.Read(ref Current.CompileCount);

    /// <summary>Record one compilation of VHDL text (see <see cref="CompileCount"/>).</summary>
    public static void RecordCompile() => Interlocked.Increment(ref Current.CompileCount);

    /// <summary>Record a completed expression compilation (also counted by <see cref="CompileCount"/>).</summary>
    public static void RecordExpressionCompile(long stopwatchTicks)
    {
        var counters = Current;
        Interlocked.Increment(ref counters.CompileCount);
        if (!Enabled) return;
        Interlocked.Increment(ref counters.ExpressionCompileCount);
        Interlocked.Add(ref counters.ExpressionCompileTicks, stopwatchTicks);
    }

    /// <summary>Record a Tokenizer.EvaluateToken invocation.</summary>
    public static void RecordTokenizerEvaluateToken(long stopwatchTicks)
    {
        if (!Enabled) return;
        var counters = Current;
        Interlocked.Increment(ref counters.TokenizerEvaluateTokenCount);
        Interlocked.Add(ref counters.TokenizerEvaluateTokenTicks, stopwatchTicks);
    }

    /// <summary>Record an Architecture.SyntetizeAssingations invocation.</summary>
    public static void RecordSyntetizeAssignations(long stopwatchTicks)
    {
        if (!Enabled) return;
        var counters = Current;
        Interlocked.Increment(ref counters.SyntetizeAssignationsCount);
        Interlocked.Add(ref counters.SyntetizeAssignationsTicks, stopwatchTicks);
    }

    /// <summary>
    /// Produce a single-line summary matching the KMILA_SIM_PHASE_TRACE
    /// convention. Callers gate on <see cref="Enabled"/> before emit.
    /// </summary>
    public static string Summarize() =>
        $"[kmila-parse-profile] " +
        $"ExpressionCompile={ExpressionCompileCount} in {ExpressionCompileMs}ms | " +
        $"TokenizerEvaluateToken={TokenizerEvaluateTokenCount} in {TokenizerEvaluateTokenMs}ms | " +
        $"SyntetizeAssignations={SyntetizeAssignationsCount} in {SyntetizeAssignationsMs}ms";

    private static long TicksToMs(long ticks) =>
        (long)(ticks * 1000.0 / Stopwatch.Frequency);
}
