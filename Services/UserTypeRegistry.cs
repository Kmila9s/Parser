namespace Parser.Services;

/// <summary>
/// The catalogue of user-defined VHDL type names one analysis has resolved
/// (<see cref="ParserContext.Types"/>, v3.2.7 C1). Populated by the host (typically
/// <c>ProgramBuilder.EnsureLibrariesCompiledForBuildAsync</c>) right before
/// the parser walks the file, from the <see cref="Type"/>-kind symbols
/// returned by <c>LibraryCompiler</c>. Consulted by
/// <see cref="Parser.Models.Constants.FindTypoSuggestion"/> so a user who
/// imports a custom type via <c>use my_lib.my_pkg.all</c> and then misspells
/// it (e.g. <c>coeficient_array_t</c> vs <c>coefficient_array_t</c>) gets a
/// "did you mean" hint instead of an opaque UNKNOWN data type.
/// </summary>
/// <remarks>
/// One per analysis, passed explicitly (v3.2.7 C3c1). Comparison is case-insensitive — VHDL
/// identifiers are case-folded.
/// </remarks>
public sealed class UserTypeRegistry
{
    private readonly HashSet<string> _names =
        new(StringComparer.OrdinalIgnoreCase);

    internal UserTypeRegistry() { }

    /// <summary>Records a user-defined type name. No-op for null / empty.</summary>
    public void Register(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        _names.Add(name);
    }

    /// <summary>
    /// True when <paramref name="name"/> matches a registered type, regardless
    /// of casing. Used by <see cref="Parser.Models.Constants.FindTypoSuggestion"/>
    /// to short-circuit suggestions when the user typed an exact match.
    /// </summary>
    public bool IsKnown(string name)
        => !string.IsNullOrEmpty(name) && _names.Contains(name);

    /// <summary>
    /// Every registered type name. Iteration order is not guaranteed.
    /// </summary>
    public IEnumerable<string> All => _names;

    /// <summary>
    /// Drops every entry. Callers (build orchestration code) invoke this at
    /// the start of each build pass so stale entries from a previously-built
    /// project can't leak into the next one's suggestions.
    /// </summary>
    public void Clear() => _names.Clear();
}
