namespace Parser.Models;
using Interpreter.Engine.Models;
using static Parser.Models.Constants;
using static Parser.Models.Constants.ParseExceptions;

/// <summary>
/// Represents errors that occur during VHDL parsing.
/// Provides detailed error messages with line:col information and context.
/// An error of the design (<see cref="SourceException"/>, v3.3.3 N1): its line, column, context, file (an error of an
/// elaborated design located back in the child's file, G82) and its reason without the position (what
/// <see cref="Relocated"/> re-formats) are the base's.
/// </summary>
public class ParserException : SourceException, IRelocatable<ParserException>
{
    /// <summary>Gets the error code if one was specified.</summary>
    public ParseExceptions? ErrorCode { get; }

    private ParserException(string reason, int line, int col, string? context, ParseExceptions? code, string file, Exception? inner)
        : base(FormatMessage(reason, line, col, context, file), reason, line, col, context, file, inner) => ErrorCode = code;

    /// <summary>
    /// This error located at <paramref name="line"/> of <paramref name="file"/> (the
    /// origin of a line of an elaborated text, G82): the same reason, its position re-formatted.
    /// </summary>
    public ParserException Relocated(string file, int line) => new(Reason, line, Column, Context, ErrorCode, file, this);

    /// <summary>
    /// Initializes a new instance of the <see cref="ParserException"/> class.
    /// </summary>
    public ParserException() : this("Unknown parsing error") { }

    /// <summary>
    /// Initializes a new instance of the <see cref="ParserException"/> class with a specified error message.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    public ParserException(string message) : base(message, message) { }

    /// <summary>
    /// An error at <paramref name="line"/>:<paramref name="col"/> of <paramref name="file"/>, a file other than the
    /// text being parsed (a clause read before the parse, as a <c>use</c> of a library that is not there).
    /// </summary>
    public static ParserException InFile(string reason, string file, int line, int col) => new(reason, line, col, null, null, file, null);

    /// <summary>
    /// Initializes a new instance with message and location.
    /// </summary>
    public ParserException(string message, int line, int col)
        : base(FormatMessage(message, line, col, null), message, line, col) { }

    /// <summary>
    /// Initializes a new instance with message, location, and context; <paramref name="innerException"/>
    /// is the failure it reports, when there is one (rule 25: propagated with its context).
    /// </summary>
    public ParserException(string message, int line, int col, string? context, Exception? innerException = null)
        : base(FormatMessage(message, line, col, context), message, line, col, context, inner: innerException) { }

    /// <summary>
    /// Initializes a new instance with a token for location information.
    /// </summary>
    public ParserException(string message, Token? token)
        : base(FormatMessage(message, token), message, token is null ? 0 : token.Line + 1, token is null ? 0 : token.Col + 1, token?.Value) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="ParserException"/> class with a specified error message and a reference to the inner exception that is the cause of this exception.
    /// </summary>
    public ParserException(string message, Exception innerException) : base(message, message, inner: innerException) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="ParserException"/> class with a specific error code.
    /// </summary>
    /// <param name="ExceptionCode">The error code from <see cref="ParseExceptions"/>.</param>
    public ParserException(ParseExceptions ExceptionCode) : this(GetErrorDescription(ExceptionCode)) => ErrorCode = ExceptionCode;

    /// <summary>
    /// Initializes a new instance of the <see cref="ParserException"/> class with a specific error code and line/column numbers.
    /// </summary>
    public ParserException(ParseExceptions ExceptionCode, int line, int col)
        : this(GetErrorDescription(ExceptionCode), line, col) => ErrorCode = ExceptionCode;

    /// <summary>
    /// Initializes a new instance with error code, location, and context.
    /// </summary>
    public ParserException(ParseExceptions ExceptionCode, int line, int col, string? context)
        : this(GetErrorDescription(ExceptionCode), line, col, context) => ErrorCode = ExceptionCode;

    /// <summary>
    /// Initializes a new instance with error code and token.
    /// </summary>
    public ParserException(ParseExceptions ExceptionCode, Token? token)
        : this(GetErrorDescription(ExceptionCode), token) => ErrorCode = ExceptionCode;

    /// <summary>
    /// Formats the error message with location and context.
    /// </summary>
    private static string FormatMessage(string message, int line, int col, string? context, string? file = null)
    {
        string location = line <= 0 ? "" : col > 0 ? $" at Line {line}:{col}" : $" at Line {line}";
        if (line > 0 && file is not null) location += $" in {System.IO.Path.GetFileName(file)}";
        string contextStr = !string.IsNullOrEmpty(context) ? $" (near '{context}')" : "";
        return $"{message}{location}{contextStr}";
    }

    /// <summary>
    /// Formats the error message with token information.
    /// </summary>
    // The column is left to Diagnostic, which places the token in the source line as written:
    // the tokenizer only sees trimmed text, so Token.Col is the token's index on its line.
    private static string FormatMessage(string message, Token? token)
    {
        if (token == null)
            return $"{message} at end of input";

        return $"{message} at Line {token.Line + 1} (found {token.Describe()})";
    }

    /// <summary>
    /// Gets a human-readable description for the error code.
    /// </summary>
    private static string GetErrorDescription(ParseExceptions code)
    {
        return code switch
        {
            INITIALIZATION => "Variable/signal must be initialized before use",
            DUPLICATE_DECLARATION => "Duplicate declaration: identifier already defined in this scope",
            DUPLICATE_STRUCTURE => "Duplicate structure: entity/architecture already defined",
            MISSING_STRUCTURE => "Missing structure: referenced entity/architecture not found",
            MISSING_DECLARATION => "Undeclared identifier: variable/signal not found in scope",
            SYNTAX_ERROR => "Syntax error: unexpected token or malformed statement",
            UNKNOWN => "Unknown error occurred during parsing",
            _ => $"Parser error (code: {code})"
        };
    }

    /// <summary>
    /// Creates an exception for undeclared variable errors.
    /// </summary>
    public static ParserException UndeclaredVariable(string varName, Token? token)
    {
        return new ParserException($"no declaration for \"{varName}\"", token);   // GHDL's words
    }

    /// <summary>
    /// Creates an exception for type mismatch errors.
    /// </summary>
    public static ParserException TypeMismatch(string expected, string actual, Token? token)
    {
        return new ParserException($"Type mismatch: expected '{expected}', got '{actual}'", token);
    }
}