using Parser.Models;
using Parser.Services;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Parser.Repositories;

/// <summary>
/// Responsible for reading VHDL source code (from a string) and converting it into a sequence of tokens.
/// </summary>
public class Tokenizer{
    /// <summary>
    /// Gets the last error message that occurred during tokenization.
    /// </summary>
    public string LastError { get; private set; }
    /// <summary>Per-line buckets of raw token strings paired with the originating 0-based line index.</summary>
    private List<(List<string>, int)> _tokens;
    /// <summary>Final classified token list, populated by <see cref="Evaluate"/>.</summary>
    private List<Token> _typeDictionary;
    /// <summary>
    /// Compiled token-classification regexes, one per <see cref="Constants.TYPE"/>.
    /// Order of evaluation in <see cref="Evaluate"/> is significant — operators
    /// and parenthesis are matched before identifiers so symbolic tokens are
    /// not swallowed as names.
    /// </summary>
    /// <remarks>
    /// F-G-08 pass 5 (2026-07-22): hoisted from per-instance fields to
    /// static-readonly. Each Regex here uses <see cref="RegexOptions.Compiled"/>
    /// which IL-emits the state machine on first construction; the
    /// pre-pass-5 shape allocated all 10 regexes per <c>new Tokenizer(...)</c>
    /// call. Because <c>Operation..ctor</c> calls <c>new Tokenizer()</c>
    /// on every concurrent assignment, the elaborated capstone paid
    /// hundreds × 10 compile-to-IL passes before the delta engine even
    /// started. Static fields collapse this to 10 one-shot compilations
    /// per process. Regex objects with <c>Compiled</c> are thread-safe
    /// per Microsoft docs — safe to share.
    /// </remarks>
    private static readonly RegexOptions _regexIgnoreCase = RegexOptions.IgnoreCase | RegexOptions.Compiled;
    private static readonly RegexOptions _regexCompiled = RegexOptions.Compiled;
    private static readonly Regex _keywordsRegex = new(Constants.KEYWORDS, _regexIgnoreCase);
    private static readonly Regex _operatorsRegex = new(Constants.OPERATORS, _regexCompiled);
    private static readonly Regex _parenthesisRegex = new(Constants.PARENTHESIS, _regexCompiled);
    private static readonly Regex _literalsRegex = new(Constants.LITERALS, _regexIgnoreCase);
    private static readonly Regex _qualifiedIdentifiersRegex = new(Constants.QUALIFIED_IDENTIFIERS, _regexCompiled);
    private static readonly Regex _identifiersRegex = new(Constants.IDENTIFIERS, _regexCompiled);
    private static readonly Regex _separatorsRegex = new(Constants.SEPARATORS, _regexCompiled);
    private static readonly Regex _functionsRegex = new(Constants.FUNCTIONS, _regexCompiled);
    private static readonly Regex _timeRegex = new(Constants.TIME_VARIABLES, RegexOptions.IgnoreCase);
    private static readonly Regex _vectorAttributes = new(Constants.VECTORS_ATTRIBUTES, _regexCompiled);
    /// <summary>Current 0-based line index being processed; advanced by <see cref="ReadString"/>.</summary>
    private int _currentLine = 0;

    /// <summary>The analysis this tokenizer reads for (its notices and counters).</summary>
    private readonly ParserContext _context;

    /// <summary>
    /// A tokenizer for the analysis of <paramref name="context"/>: the forms GHDL rejects that it reads anyway go to
    /// its notices, and its work to its counters (v3.2.7 C3c1).
    /// </summary>
    public Tokenizer(ParserContext context)
    {
        _context = context;
        LastError = "";
        _tokens = new();
        _typeDictionary = new();
    }
    /// <summary>
    /// Tokenizes a single line of VHDL code provided as a string.
    /// </summary>
    /// <param name="RawData">The raw VHDL code string.</param>
    public void ReadString(string RawData)
    {
        _currentLine = 0;
        TokenizeLine(RawData);
    } 
    /// <summary>
    /// Gets the list of classified tokens.
    /// </summary>
    /// <returns>A list of <see cref="Token"/> objects.</returns>
    public List<Token> GetDictionaryType() => _typeDictionary;
    /// <summary>
    /// Performs the tokenization for a single line of code.
    /// </summary>
    /// <param name="line">The line of code to tokenize.</param>
    public void TokenizeLine(string line){
        List<string> tokens = new();
        line = NormalizeLiterals(line, _currentLine + 1);
        var preTokens = TokenizeSpaces(line.Trim());
        foreach(var token in preTokens) tokens.AddRange(TokenizeSpecialCharacters(token.Trim()));
        _tokens.Add((tokens, _currentLine ++));
    }

    /// <summary>
    /// Compiled regex matching VHDL based-integer literals like
    /// `2#1010#`, `8#777#`, `10#42#`, `16#FF_E0#`. The lexer splits on
    /// `#` as a special character, which would break these literals into
    /// three tokens, so we convert them to their decimal-integer
    /// equivalent before the special-character pass runs. The semantics
    /// are preserved — these are integer literals, and a plain decimal
    /// integer occupies the same VHDL grammar slot.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex BasedLiteralRe =
        new(@"(?<![\w#])(?<base>\d+)#(?<digits>[0-9A-Fa-f_]+)#",
            System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Matches VHDL bit-string literals with a base specifier — <c>B"…"</c>,
    /// <c>O"…"</c>, <c>X"…"</c> (any case). IEEE 1076 allows underscores between
    /// their digits as visual separators (e.g. <c>x"3243_1DAC"</c>).
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex BitStringLiteralRe =
        new(@"(?<![\w""])(?<base>[bBoOxX])""(?<digits>[0-9A-Fa-f_]*)""",
            System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Rewrites literal forms the token classifier can't take as written:
    /// based integers (bases 2..16) become their decimal value, and the
    /// separator underscores of bit-string literals are dropped. Both keep
    /// the literal's meaning; this is the single place every consumer of
    /// literal tokens (synthesis, case choices, engine) benefits from.
    /// </summary>
    /// <exception cref="Models.ParserException">A based literal with a digit its base does not have (GHDL rejects it; one too large for an integer is read with its exact value and a notice).</exception>
    private string NormalizeLiterals(string line, int lineNumber)
    {
        if (string.IsNullOrEmpty(line)) return line;
        if (line.Contains('#'))
        {
            line = BasedLiteralRe.Replace(line, m =>
            {
                if (!int.TryParse(m.Groups["base"].Value, out var b) || b < 2 || b > 16) return m.Value;
                var digits = m.Groups["digits"].Value.Replace("_", string.Empty);
                // Convert.ToInt64 takes bases 2, 8, 10 and 16 only; any base 2..16 is read here.
                System.Numerics.BigInteger value = 0;
                foreach (char c in digits)
                {
                    int digit = char.IsDigit(c) ? c - '0' : char.IsAsciiLetter(c) ? char.ToLowerInvariant(c) - 'a' + 10 : 99;
                    if (digit >= b)
                        throw new Models.ParserException($"the based literal {m.Value} has the digit '{c}', which base {b} does not have", lineNumber, 0, m.Value);
                    value = value * b + digit;
                }
                if (value > long.MaxValue)
                    // GHDL rejects it; Kmila keeps its exact value (rule 26).
                    _context.Report("GHDL-LITERAL-RANGE", m.Value, "literal beyond integer bounds",
                        $"reads {m.Value} as its exact value {value}", lineNumber);
                return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            });
        }
        if (lineNumber > 0 && line.Contains('_'))
            OutsideStrings(line, part =>
            {
                // G140: GHDL rejects an identifier that ends with '_' (IEEE 1076 15.4.2); Kmila reads it as written.
                foreach (System.Text.RegularExpressions.Match m in TrailingUnderscoreRe.Matches(part))
                    _context.Report("GHDL-IDENTIFIER-UNDERSCORE", m.Value, "an identifier cannot finish with '_'",
                        $"reads '{m.Value}' as the name written", lineNumber);
                return part;
            });
        if (line.Contains('_') && line.Contains('"'))
        {
            line = BitStringLiteralRe.Replace(line, m =>
                m.Groups["digits"].Value.Contains('_')
                    ? $"{m.Groups["base"].Value}\"{m.Groups["digits"].Value.Replace("_", string.Empty)}\""
                    : m.Value);
        }
        if (line.Contains('e') || line.Contains('E'))
            line = OutsideStrings(line, part => ExponentLiteralRe.Replace(part, m => Positional(m) ?? m.Value));
        return line;
    }

    /// <summary>An identifier that ends with '_' (G140), outside character literals and extended identifiers.</summary>
    private static readonly System.Text.RegularExpressions.Regex TrailingUnderscoreRe =
        new(@"(?<![\w\\'])[A-Za-z][A-Za-z0-9_]*_(?!\w)", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// A decimal literal with an exponent (<c>6.0725293500888142e-01</c>, <c>2.5E+3</c>, <c>1e3</c>): the sign of
    /// the exponent is not split from it (C24b: the tokenizer read <c>e - 01</c>).
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex ExponentLiteralRe =
        new(@"(?<![\w.#])(?<int>\d[\d_]*)(?:\.(?<frac>\d[\d_]*))?[eE](?<sign>[+-]?)(?<exp>\d[\d_]*)(?![\w.])",
            System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// The literal <paramref name="m"/> written without its exponent, by moving its point (the same value,
    /// exactly: <c>6.07e-01</c> is <c>0.607</c>, <c>2.5E+3</c> is <c>2500.0</c>); null for an integer with a
    /// negative exponent, which VHDL does not allow (the text stays as written).
    /// </summary>
    private static string? Positional(System.Text.RegularExpressions.Match m)
    {
        string whole = m.Groups["int"].Value.Replace("_", ""), fraction = m.Groups["frac"].Value.Replace("_", "");
        bool real = m.Groups["frac"].Success;
        if (!int.TryParse(m.Groups["exp"].Value.Replace("_", ""), out int exponent)) return null;
        if (m.Groups["sign"].Value == "-") exponent = -exponent;
        if (!real && exponent < 0) return null;
        string digits = whole + fraction;
        int point = whole.Length + exponent;   // where the point falls in digits
        if (point <= 0) digits = new string('0', 1 - point) + digits;
        else if (point > digits.Length) digits += new string('0', point - digits.Length);
        point = Math.Max(point, 1);
        string integer = digits[..point].TrimStart('0'), rest = digits[point..].TrimEnd('0');
        if (integer.Length == 0) integer = "0";
        return real ? $"{integer}.{(rest.Length == 0 ? "0" : rest)}" : integer;
    }

    /// <summary><paramref name="line"/> with <paramref name="rewrite"/> applied to its text outside string literals.</summary>
    private static string OutsideStrings(string line, Func<string, string> rewrite)
    {
        var result = new System.Text.StringBuilder(line.Length);
        int start = 0;
        while (start < line.Length)
        {
            int quote = line.IndexOf('"', start);
            if (quote < 0) { result.Append(rewrite(line[start..])); break; }
            result.Append(rewrite(line[start..quote]));
            int close = line.IndexOf('"', quote + 1);
            int end = close < 0 ? line.Length : close + 1;
            result.Append(line, quote, end - quote);
            start = end;
        }
        return result.ToString();
    }

    /// <summary>
    /// Same as <see cref="TokenizeLine(string)"/> but stamps the produced
    /// tokens with an explicit source-file line index rather than the
    /// internal call-order counter. Used by callers that have already
    /// stripped blank/comment-only lines from the input but still want
    /// downstream diagnostics to reference original file line numbers.
    /// </summary>
    /// <param name="line">The line of code to tokenize.</param>
    /// <param name="sourceLineZeroBased">
    /// 0-based original file line index. The error formatter adds +1
    /// when rendering it as "Line N", so callers should pass the index
    /// (i.e. <c>i</c> from <c>for (int i = 0; ...)</c>) not the 1-based
    /// number.
    /// </param>
    public void TokenizeLineAt(string line, int sourceLineZeroBased){
        List<string> tokens = new();
        line = NormalizeLiterals(line, sourceLineZeroBased + 1);
        var preTokens = TokenizeSpaces(line.Trim());
        foreach(var token in preTokens) tokens.AddRange(TokenizeSpecialCharacters(token.Trim()));
        _tokens.Add((tokens, sourceLineZeroBased));
        // Keep _currentLine aligned so any later TokenizeLine() call lands
        // beyond the highest seen number rather than reverting to 0.
        if (sourceLineZeroBased >= _currentLine) _currentLine = sourceLineZeroBased + 1;
    }
    /// <summary>
    /// Tokenizes a single line and returns the raw string tokens.
    /// </summary>
    /// <param name="line">The line of code to tokenize.</param>
    /// <returns>An array of string tokens.</returns>
    public string[] TokenizeLineReturn(string line){
        List<string> tokens = new();
        line = NormalizeLiterals(line, 0);
        var preTokens = TokenizeSpaces(line);
        foreach(var token in preTokens) tokens.AddRange(TokenizeSpecialCharacters(token));
        return tokens.ToArray();
    }
    /// <summary>
    /// VHDL string, bit-string and character literals, which are indivisible
    /// tokens (G56): <c>"…"</c> with <c>""</c> as an escaped quote, optionally
    /// glued to a base specifier (<c>x"FF"</c>, VHDL-2008 <c>12ux"F"</c>), and
    /// <c>'c'</c> when the tick does not follow a name (<c>a'event</c>,
    /// <c>t'(…)</c> and <c>s(1)'length</c> are attributes/qualifications).
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex LiteralRe =
        new(@"(?<!\w)\d*[uUsS]?[bBoOxXdD]""(?:[^""]|"""")*""|""(?:[^""]|"""")*""|(?<![\w)\]])'.'",
            System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Splits a line on blanks and tabs outside literals (a literal is never
    /// split: <c>"a: b"</c> stays one piece) after removing its comment.
    /// </summary>
    private List<string> TokenizeSpaces(string line){
        try{
            line = line.Trim();
            if(line.StartsWith("//", StringComparison.Ordinal)) return new();
            // Line comment out, but never a `--` inside a string literal (F-G-12a).
            line = VhdlText.StripLineComment(line);
            if(String.IsNullOrEmpty(line)) return new();
            var pieces = new List<string>();
            var piece = new System.Text.StringBuilder();
            int i = 0;
            // Most lines hold no literal: no regex pass then.
            var literals = line.AsSpan().IndexOfAny('"', '\'') < 0
                ? (IEnumerable<System.Text.RegularExpressions.Match>)[]
                : LiteralRe.Matches(line);
            foreach (var literal in literals)
            {
                AppendSplitOnBlanks(line, i, literal.Index, piece, pieces);
                piece.Append(literal.Value);
                i = literal.Index + literal.Length;
            }
            AppendSplitOnBlanks(line, i, line.Length, piece, pieces);
            if (piece.Length > 0) pieces.Add(piece.ToString());
            return pieces;
        }catch(Exception ex){
            LastError = ex.Message;
        }
        return new();
    }

    /// <summary>Appends <c>line[from..to)</c> to the current piece, closing a piece at each blank or tab.</summary>
    private static void AppendSplitOnBlanks(string line, int from, int to, System.Text.StringBuilder piece, List<string> pieces)
    {
        for (int i = from; i < to; i++)
        {
            char c = line[i];
            if (c != ' ' && c != '\t') { piece.Append(c); continue; }
            if (piece.Length > 0) { pieces.Add(piece.ToString()); piece.Clear(); }
        }
    }

    /// <summary>
    /// Splits a token by special characters (e.g., ':=', ';', '(').
    /// </summary>
    private List<string> TokenizeSpecialCharacters(string line){
        // The rest of the piece (after a literal, a separator or a special character) is split by the next iteration, not by
        // recursion: a line of thousands of parentheses must not use up the stack. The part before is split by a call, whose
        // depth is bounded (each level holds none of the delimiter that split it). Same tokens as the recursive form.
        List<string> tokens = new();
        while(!String.IsNullOrEmpty(line)){
            try{
                // F-G-12a (2026-07-18): removed `if(line.StartsWith("--")) return new();`
                // — this was a per-token safety net for the days when
                // TokenizeSpaces couldn't reliably strip line comments; it
                // fired on the recursive split of a string like `"--------"`,
                // dropping every 7-and-shorter dash run and mangling the
                // resulting message text. Comments are now correctly stripped
                // at line level by the string-aware pass in TokenizeSpaces.

                // A literal is one token wherever it sits in the piece (Tier 4.2:
                // `"10--"` must not be shredded by the `-` splitter; G56: neither
                // `"a: b"` nor `';'`); the text around it is split as usual.
                var literal = line.AsSpan().IndexOfAny('"', '\'') < 0 ? System.Text.RegularExpressions.Match.Empty : LiteralRe.Match(line);
                if (literal.Success)
                {
                    tokens.AddRange(TokenizeSpecialCharacters(line[..literal.Index]));
                    tokens.Add(literal.Value);
                    line = line[(literal.Index + literal.Length)..];
                    continue;
                }
                if(FirstOf(line, Separators) is { } separator){
                    var splitted = line.Split(separator);
                    tokens.AddRange(TokenizeSpecialCharacters(splitted[0]));
                    tokens.Add(separator);
                    line = splitted[1];
                    continue;
                }
                // Verify if exists any special character on the string "line"
                if(FirstOf(line, Constants.SPECIALS_CHARACTERS) is not { } specialCharacter){
                    tokens.Add(line);
                    break;
                }
                int index = line.IndexOf(specialCharacter, StringComparison.Ordinal);
                var begin = line.Substring(0, index);
                string end = string.Empty;
                if(index < line.Length && (line.Length - index - 1) > 0)
                    end = line.Substring(index + 1, line.Length - index - 1);
                tokens.AddRange(TokenizeSpecialCharacters(begin));
                tokens.Add(specialCharacter);
                line = end;
            }catch(Exception ex){
                // As the recursive form: a piece that fails yields no tokens of its own (the ones before it stay).
                LastError = ex.Message;
                break;
            }
        }
        return tokens;
    }

    // The compound delimiters, split before the one-character ones.
    private static readonly string[] Separators = ["?/=", "??", "?=", ":=", "<=", "=>", "**", "/=", ">="];

    // The first of the list that occurs in the line, in the list's order (by index and without delegates: it runs
    // for every piece of every line, v3.2.7 S5).
    private static string? FirstOf(string line, IReadOnlyList<string> list)
    {
        for (int i = 0; i < list.Count; i++)
            if (line.Contains(list[i], StringComparison.Ordinal)) return list[i];
        return null;
    }
    /// <summary>
    /// Evaluates all raw tokens and classifies them into <see cref="Token"/> objects.
    /// </summary>
    public void Evaluate()
    {
        _typeDictionary = EvaluateTokens();
        // Drop the raw pre-evaluation token buffer — once Evaluate() has
        // built _typeDictionary nobody else reads `_tokens`, but it used
        // to stay alive for the lifetime of the Tokenizer instance
        // (Entity / Architecture), doubling the in-memory cost of every
        // parsed source file.
        _tokens.Clear();
        _tokens.TrimExcess();
    }
    /// <summary>
    /// Classifies a single raw string token into a <see cref="Token"/> object using regular expressions.
    /// </summary>
    /// <param name="token">The raw string token.</param>
    /// <returns>A classified <see cref="Token"/>.</returns>
    private Token EvaluateToken(string token){
        var _profileStopwatch = ParseProfile.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        var evaluationToken = token.ToLowerInvariant();
        Token result;
        if(_keywordsRegex.IsMatch(evaluationToken))
            result = new(token, Constants.TYPE.KEYWORDS);
        else if(_operatorsRegex.IsMatch(evaluationToken))
            result = new(token, Constants.TYPE.OPERATORS);
        else if(_parenthesisRegex.IsMatch(evaluationToken))
            result = new(token, Constants.TYPE.PARENTHESIS);
        else if(_literalsRegex.IsMatch(evaluationToken))
            result = new(token, Constants.TYPE.LITERALS);
        else if(_qualifiedIdentifiersRegex.IsMatch(evaluationToken))
            result = new(token, Constants.TYPE.QUALIFIED_IDENTIFIERS);
        else if(_timeRegex.IsMatch(token.ToLowerInvariant()))
            result = new(token, Constants.TYPE.TIME_VARIABLES);
        else if(_identifiersRegex.IsMatch(evaluationToken))
            result = new(token, Constants.TYPE.IDENTIFIERS);
        else if(_separatorsRegex.IsMatch(evaluationToken))
            result = new(token, Constants.TYPE.SEPARATORS);
        else if(_functionsRegex.IsMatch(evaluationToken))
            result = new(token, Constants.TYPE.METHODS);
        else if(_vectorAttributes.IsMatch(evaluationToken))
            result = new(token, Constants.TYPE.VECTORS_ATTRIBUTES);
        else if(Token.IsFieldSelectorText(token))
            result = new(token, Constants.TYPE.FIELD_SELECTOR);
        else
            result = new(token, Constants.TYPE.UNKNOWN);
        if (_profileStopwatch != null)
        {
            _profileStopwatch.Stop();
            _context.Profile.RecordTokenizerEvaluateToken(_profileStopwatch.ElapsedTicks);
        }
        return result;
    }

    /// <summary>
    /// Iterates through all tokenized lines and evaluates each token.
    /// </summary>
    /// <returns>A complete list of classified <see cref="Token"/> objects for the entire source.</returns>
    private List<Token> EvaluateTokens(){
        List<Token> evaluation = new();
        _tokens.ForEach(item =>
        {
            var tokens = item.Item1;
            var line = item.Item2;
            int currentCol = 0;
            tokens.ForEach(p =>
            {
                var token = EvaluateToken(p);
                // A time unit name is a unit only after an abstract literal (`10 ns`);
                // anywhere else it is an identifier (a label `us:`, a signal `ns`).
                if (token.Type == Constants.TYPE.TIME_VARIABLES && token.Value.All(char.IsLetter)
                    && !(evaluation.Count > 0 && evaluation[^1].Value.Length > 0 && char.IsDigit(evaluation[^1].Value[^1])))
                    token.Type = Constants.TYPE.IDENTIFIERS;
                token.Line = line;
                token.Col = currentCol++;
                evaluation.Add(token);
            });
        });
        return evaluation;
    }
}