using System.Text.RegularExpressions;

namespace Parser.Models;

/// <summary>
/// The time limit a regular expression that reads a design's text runs under when it can backtrack super-linearly (Parser,
/// Interpreter and the front-ends). On a crafted text (a very long run of the same token) such a pattern takes quadratic time or
/// worse, and a match cannot observe a cancellation token, so a load could hang long past its host's wall-clock cut. Patterns that
/// stay linear on those texts do not carry it: a finite limit makes every interpreted match check the clock, which costs a load
/// about a fifth of its time on the hot ones. <c>LoadLimitsTests</c> checks the rule on every pattern a field or a generated method
/// holds; a static <c>Regex.Match(input, pattern, …)</c> call follows it by hand. One second is far beyond what a match of real
/// source takes (the worst over the bench and the IEEE packages is a few milliseconds), so no design that loads today stops loading.
/// </summary>
public static class RegexLimits
{
    /// <summary>The limit, in milliseconds, for <c>[GeneratedRegex(..., matchTimeoutMilliseconds: ...)]</c>.</summary>
    public const int TimeoutMs = 1000;

    /// <summary>The limit, for <c>new Regex(pattern, options, Timeout)</c>.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(TimeoutMs);

    /// <summary>
    /// What a user reads when a match ran out of time (rule 25): which text scan stopped and what to look for in the
    /// design. The pattern itself is Kmila's, so it goes to the inner exception, not to the message.
    /// </summary>
    public static string Describe(RegexMatchTimeoutException ex) =>
        $"Kmila stopped reading the design's text: one of its text scans took more than {TimeoutMs / 1000.0:0.#} s on a " +
        $"piece of {ex.Input.Length} characters. This happens on a very long line or statement that repeats the same " +
        "token many times (spaces, parentheses, names); split it or shorten it";
}
