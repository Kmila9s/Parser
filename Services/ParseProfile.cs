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
        private long _expressionCompileCount, _expressionCompileTicks;
        // Always counted (not gated on Enabled): the guard that a simulation compiles
        // nothing once elaborated (v3.2.2) reads it in every test run.
        private long _compileCount;
        private long _tokenizerEvaluateTokenCount, _tokenizerEvaluateTokenTicks;
        private long _syntetizeAssignationsCount, _syntetizeAssignationsTicks;

        /// <summary>
        /// Number of times VHDL text was compiled (an expression, a time expression,
        /// a case choice…) in this analysis (its load and the runs of its design). Counted always:
        /// a simulation must compile nothing once elaborated (v3.2.2, compile once).
        /// </summary>
        public long CompileCount => Interlocked.Read(ref _compileCount);

        /// <summary>Record one compilation of VHDL text (see <see cref="CompileCount"/>).</summary>
        public void RecordCompile() => Interlocked.Increment(ref _compileCount);

        /// <summary>Record a completed expression compilation (also counted by <see cref="CompileCount"/>).</summary>
        public void RecordExpressionCompile(long stopwatchTicks)
        {
            Interlocked.Increment(ref _compileCount);
            if (!Enabled) return;
            Interlocked.Increment(ref _expressionCompileCount);
            Interlocked.Add(ref _expressionCompileTicks, stopwatchTicks);
        }

        /// <summary>Record a Tokenizer.EvaluateToken invocation.</summary>
        public void RecordTokenizerEvaluateToken(long stopwatchTicks)
        {
            if (!Enabled) return;
            Interlocked.Increment(ref _tokenizerEvaluateTokenCount);
            Interlocked.Add(ref _tokenizerEvaluateTokenTicks, stopwatchTicks);
        }

        /// <summary>Record an Architecture.SyntetizeAssingations invocation.</summary>
        public void RecordSyntetizeAssignations(long stopwatchTicks)
        {
            if (!Enabled) return;
            Interlocked.Increment(ref _syntetizeAssignationsCount);
            Interlocked.Add(ref _syntetizeAssignationsTicks, stopwatchTicks);
        }

        /// <summary>
        /// Produce a single-line summary matching the KMILA_SIM_PHASE_TRACE
        /// convention. Callers gate on <see cref="Enabled"/> before emit.
        /// </summary>
        public string Summarize() =>
            $"[kmila-parse-profile] " +
            $"ExpressionCompile={Interlocked.Read(ref _expressionCompileCount)} in {TicksToMs(Interlocked.Read(ref _expressionCompileTicks))}ms | " +
            $"TokenizerEvaluateToken={Interlocked.Read(ref _tokenizerEvaluateTokenCount)} in {TicksToMs(Interlocked.Read(ref _tokenizerEvaluateTokenTicks))}ms | " +
            $"SyntetizeAssignations={Interlocked.Read(ref _syntetizeAssignationsCount)} in {TicksToMs(Interlocked.Read(ref _syntetizeAssignationsTicks))}ms";
    }

    private static long TicksToMs(long ticks) =>
        (long)(ticks * 1000.0 / Stopwatch.Frequency);
}
