using System.Collections.Specialized;
using static Parser.Models.Constants;

namespace Parser.Models;

/// <summary>
/// Represents a VHDL variable, signal, constant, or port.
/// </summary>
public class Variable : IValueCell {
    private string _name = string.Empty;
    private string _nameLower = string.Empty;
    /// <summary>
    /// Gets or sets the name of the variable.
    /// </summary>
    /// <remarks>
    /// F-G-08 pass 5 (2026-07-22): backing field + <c>_nameLower</c> cache.
    /// Pre-pass-5 the case-insensitive <see cref="Equals"/> /
    /// <see cref="GetHashCode"/> allocated a fresh <c>ToLower()</c> string per
    /// call. On the elaborated capstone every <c>HashSet&lt;Variable&gt;.Contains</c>
    /// (thousands per delta cycle) took 2–3 allocations. Cache is refreshed
    /// on every <c>Name</c> setter call so late renames stay coherent.
    /// </remarks>
    public string Name
    {
        get => _name;
        set
        {
            _name = value ?? string.Empty;
            _nameLower = _name.ToLowerInvariant();
        }
    }
    /// <summary>
    /// Gets or sets whether this is a stub variable (created for undeclared identifiers).
    /// </summary>
    public bool IsStub { get; set; } = false;

    /// <summary>
    /// True when <see cref="Type"/> is a placeholder, not the object's real type —
    /// the result of a function known only by its signature. Type/width validation
    /// skips such values; evaluation is unaffected (unlike <see cref="IsStub"/>).
    /// </summary>
    public bool HasPlaceholderType { get; set; }

    /// <summary>
    /// The declared type mark (lower case), resolved through user subtypes to the
    /// predefined/user type it constrains: <c>signed</c>, <c>std_ulogic</c>,
    /// <c>std_logic_vector</c>, a record/enum/array type name… The storage
    /// classification <see cref="Type"/> merges several of these (std_logic and
    /// std_ulogic, signed and unsigned); this keeps them apart for resolution
    /// (<see cref="TypeMarks.IsResolved"/>) and signed arithmetic
    /// (<see cref="TypeMarks.SignednessOf"/>). Null when unknown.
    /// </summary>
    public string? TypeMark { get; set; }

    /// <summary>
    /// Gets or sets the custom type name for record/array types.
    /// Used when the variable is declared with a user-defined type.
    /// v0.15.0: Added to support record type field access.
    /// </summary>
    public string? CustomTypeName { get; set; } = null;

    /// <summary>
    /// The name of the user-defined ENUMERATION type this signal/variable was
    /// declared with (e.g. `state_type`), or null if not an enum. Kept separate
    /// from <see cref="CustomTypeName"/> (which gates record/array handling and the
    /// case numeric/exhaustiveness checks) so enum typing never disturbs those.
    /// Used by the type-precise cross-enum case check (precise-C10).
    /// </summary>
    public string? EnumTypeName { get; set; } = null;

    /// <summary>
    /// Literals of <see cref="EnumTypeName"/> in declaration order; a value's
    /// position in this list is its encoding (record fields, VCD).
    /// </summary>
    public IReadOnlyList<string>? EnumLiterals { get; set; } = null;

    /// <summary>
    /// Bit layout when this object is of a record type (its value is the packed
    /// fields, first field leftmost); null otherwise.
    /// </summary>
    public RecordLayout? Layout { get; set; } = null;

    /// <summary>
    /// For arrays (<see cref="ElementSize"/> &gt; 0): template of one element's
    /// subtype (record layout, vector range), so a path like <c>m(i).lo</c> can
    /// continue past the element. Null for arrays of scalars and non-arrays.
    /// </summary>
    public Variable? ElementShape { get; set; } = null;

    /// <summary>True for a number (integer/natural), false for an enumeration stored as INTEGER.</summary>
    public bool IsInteger => _dataType is DATATYPES.INTEGER or DATATYPES.NATURAL && EnumLiterals is null && EnumTypeName is null;

    /// <summary>
    /// A fresh object with this one's name, current value, type, size and
    /// declared shape — the per-call copy of a function/procedure local.
    /// </summary>
    public Variable CloneShaped()
    {
        var clone = new Variable(Name, Value?.ToString() ?? string.Empty, Type) { Size = Size };
        clone.CopyShapeFrom(this);
        return clone;
    }

    /// <summary>
    /// Copies the declared shape of <paramref name="other"/> — custom/enum type
    /// names, array geometry, declared range and record layout — onto this object.
    /// The single way to give a re-created local (function/procedure frames,
    /// materialised constants) the same indexing/field rules as its declaration.
    /// </summary>
    public void CopyShapeFrom(Variable other)
    {
        CustomTypeName = other.CustomTypeName;
        TypeMark = other.TypeMark;
        EnumTypeName = other.EnumTypeName;
        EnumLiterals = other.EnumLiterals;
        ElementSize = other.ElementSize;
        ArrayLength = other.ArrayLength;
        ElementShape = other.ElementShape;
        Layout = other.Layout;
        CallRange = other.CallRange;
        FormalRangePerCall = other.FormalRangePerCall;
        CallInitial = other.CallInitial;
        Dimensions = other.Dimensions;
        if (other.HasDeclaredRange)
            SetDeclaredRange(other.LeftBound!.Value, other.RightBound!.Value, other.IsDownto);
    }

    /// <summary>
    /// The index range of a subprogram local written with the subprogram's parameters
    /// (<c>0 to n - 1</c>, <c>w'length - 1 downto 0</c>), as text: elaborated at each call (v3.2.5,
    /// LRM 14.4.2), since it cannot be known when the body is read. Null for any other object.
    /// </summary>
    public string? CallRange { get; set; }

    /// <summary>
    /// True for a subprogram formal whose index range is its actual's (an unconstrained formal):
    /// the body is compiled once and each call gives it its range (v3.2.5 D7).
    /// </summary>
    public bool FormalRangePerCall { get; set; }

    /// <summary>
    /// True when the object's index range is known only at each call of its subprogram: a local
    /// written with the parameters (<see cref="CallRange"/>) or an unconstrained formal
    /// (<see cref="FormalRangePerCall"/>). Its attributes and loops over it read the range then.
    /// </summary>
    public bool RangePerCall => CallRange is not null || FormalRangePerCall;

    /// <summary>
    /// The initial value of a subprogram local that reads objects (<c>variable y : real := abs(x)</c>,
    /// <c>constant neg : boolean := x &lt; 0.0</c>), as text: evaluated at each call (LRM 14.4.2), since
    /// the parameters are only known then. Null for any other object.
    /// </summary>
    public string? CallInitial { get; set; }

    /// <summary>2 for a two-dimensional array (stored as an array of rows, G127), else 0.</summary>
    public int Dimensions { get; set; }

    /// <summary>
    /// For an alias of an object (G138), the target as written (<c>a(7 downto 4)</c>, <c>r.f</c>): every
    /// reference to the alias reads and writes it. Null for any other object.
    /// </summary>
    public string? AliasOf { get; set; }

    /// <summary>The alias's own index range when its subtype renumbers the target's (<c>alias hi : slv(3 downto 0) is a(7 downto 4)</c>), else null.</summary>
    public (int Left, int Right, bool Downto)? AliasRange { get; set; }

    /// <summary>The index range of the target part (the slice written, or the whole object's), when static; else null.</summary>
    public (int Left, int Right, bool Downto)? AliasTargetRange { get; set; }

    /// <summary>
    /// For variables declared with a user array type (e.g. `signal mem : rom_t`
    /// where `rom_t` is `array(0 to 7) of std_logic_vector(7 downto 0)`), the
    /// per-element width in bits. Stays at 0 for scalar / plain vector signals,
    /// which means "treat indexed access as single-bit" (the legacy path).
    /// When set, indexed reads via DynamicIndex / DeferredIndex extract an
    /// ElementSize-wide slice instead of a single character, matching VHDL
    /// element-access semantics for arrays of vectors.
    /// </summary>
    public int ElementSize { get; set; } = 0;

    /// <summary>
    /// Number of elements in the array (e.g. 8 for `array(0 to 7) of ...`).
    /// 0 for non-array variables.
    /// </summary>
    public int ArrayLength { get; set; } = 0;

    /// <summary>
    /// Declared range left bound (VHDL <c>'left</c>) — the index of the leftmost
    /// element of the declaration, e.g. 7 for <c>(7 downto 0)</c> or 0 for
    /// <c>(0 to 7)</c>. <c>null</c> means the declared range was never recorded;
    /// callers then fall back to the conventional <c>(Size-1 downto 0)</c> form.
    /// Range bug fix (2026-10): stored so index/slice/attribute resolution honours
    /// ascending (<c>to</c>) and non-zero-low-bound ranges instead of assuming
    /// 0-based descending.
    /// </summary>
    public int? LeftBound { get; set; } = null;

    /// <summary>Declared range right bound (VHDL <c>'right</c>). See <see cref="LeftBound"/>.</summary>
    public int? RightBound { get; set; } = null;

    /// <summary>
    /// Declared range direction: <c>true</c> for <c>downto</c> (the default),
    /// <c>false</c> for <c>to</c>. Only meaningful once <see cref="HasDeclaredRange"/>.
    /// </summary>
    public bool IsDownto { get; set; } = true;

    /// <summary>True when an explicit declared range (both bounds) has been recorded.</summary>
    public bool HasDeclaredRange => LeftBound.HasValue && RightBound.HasValue;

    /// <summary>
    /// Records the declared range on this variable. Pass the left bound, right
    /// bound and direction exactly as written in VHDL (e.g. <c>(7, 0, true)</c>
    /// for <c>(7 downto 0)</c>, <c>(0, 7, false)</c> for <c>(0 to 7)</c>).
    /// </summary>
    public void SetDeclaredRange(int left, int right, bool isDownto)
    {
        LeftBound = left;
        RightBound = right;
        IsDownto = isDownto;
    }

    /// <summary>Forgets the declared range (a subprogram slot given back its shape without one, v3.2.5 D7).</summary>
    public void ClearDeclaredRange()
    {
        LeftBound = null;
        RightBound = null;
    }

    /// <summary>
    /// Maps a VHDL index into a 0-based position in the MSB-first value string.
    /// With a recorded range: descending → <c>left - index</c>; ascending →
    /// <c>index - left</c>. Without one, falls back to <c>valueLength-1-index</c>,
    /// which is byte-identical to the legacy behaviour for <c>(N-1 downto 0)</c>
    /// vectors — so only <c>to</c>/offset ranges change. <paramref name="valueLength"/>
    /// is the current length of the value string the offset indexes into.
    /// </summary>
    public int IndexToOffset(int index, int valueLength) =>
        HasDeclaredRange ? OffsetInRange(LeftBound!.Value, IsDownto, index) : valueLength - 1 - index;

    /// <summary>
    /// Position of <paramref name="index"/> counted from the leftmost element of
    /// a range that starts at <paramref name="left"/> and runs
    /// <c>downto</c> (<paramref name="isDownto"/>) or <c>to</c>. The single
    /// index→position rule for vectors and arrays.
    /// </summary>
    public static int OffsetInRange(int left, bool isDownto, int index) =>
        isDownto ? left - index : index - left;

    /// <summary>
    /// For a VHDL slice with bounds <paramref name="high"/> (numerically larger)
    /// and <paramref name="low"/> (numerically smaller), returns the start
    /// position in the MSB-first value string and the slice width. The start is
    /// whichever bound maps to the smaller storage offset, so the extracted
    /// substring stays in declaration (left-to-right) order for both directions.
    /// </summary>
    public (int startPos, int width) SliceToSpan(int high, int low, int valueLength)
    {
        int width = Math.Abs(high - low) + 1;
        int offHigh = IndexToOffset(high, valueLength);
        int offLow = IndexToOffset(low, valueLength);
        return (Math.Min(offHigh, offLow), width);
    }

    private DATATYPES _dataType = DATATYPES.UNKNOWN;
    /// <summary>
    /// Gets or sets the data type of the variable.
    /// </summary>
    public DATATYPES Type { get => _dataType; set{
        _dataType = value;
        switch(value){
            case DATATYPES.STD_LOGIC:
                if(Value == null)
                    Value = "U";
            break;
            case DATATYPES.STD_LOGIC_VECTOR:
                // Don't initialize _value here - let Size setter handle it
                // If we set _value = "U" here, Size setter will see non-null value
                // and incorrectly calculate size as 1 instead of declared vector width
            break;
            default:
                Value = Value;
            break;
        }
    } }
    /// <summary>
    /// A type mark in lower case, with numeric_std 2008's other names of its types as their own:
    /// <c>unresolved_unsigned</c> and <c>u_unsigned</c> are <c>unsigned</c>, <c>unresolved_signed</c> and
    /// <c>u_signed</c> are <c>signed</c> (VHDL-2008; fixed_pkg uses them, C24b).
    /// </summary>
    public static string CanonicalMark(string mark) => mark.ToLowerInvariant() switch
    {
        "unresolved_unsigned" or "u_unsigned" => "unsigned",
        "unresolved_signed" or "u_signed" => "signed",
        var other => other,
    };

    /// <summary>
    /// Converts a string representation of a data type to its corresponding DATATYPES enum value.
    /// </summary>
    /// <param name="type">The string value of the data type.</param>
    /// <returns>The <see cref="DATATYPES"/> enum member.</returns>
    public static DATATYPES GetDatatype(string type) {
        string typeLower = CanonicalMark(type);
        return typeLower switch {
            "std_logic" => DATATYPES.STD_LOGIC,
            "std_ulogic" => DATATYPES.STD_LOGIC,
            "signed" => DATATYPES.STD_LOGIC_VECTOR,
            "unsigned" => DATATYPES.STD_LOGIC_VECTOR,
            "std_logic_vector" => DATATYPES.STD_LOGIC_VECTOR,
            "std_ulogic_vector" => DATATYPES.STD_LOGIC_VECTOR,
            "bit_vector" => DATATYPES.STD_LOGIC_VECTOR,
            "boolean_vector" => DATATYPES.STD_LOGIC_VECTOR,
            "integer_vector" => DATATYPES.STD_LOGIC_VECTOR,
            "natural" => DATATYPES.NATURAL,
            "positive" => DATATYPES.NATURAL, // positive is subtype of natural
            "integer" => DATATYPES.INTEGER,
            "bit" => DATATYPES.BIT,
            "boolean" => DATATYPES.BOOLEAN,
            "hex" => DATATYPES.HEX,
            "range" => DATATYPES.RANGE,
            "character" => DATATYPES.CHARACTER,
            "string" => DATATYPES.STRING,
            "time" => DATATYPES.INTEGER, // treat time as integer for simplicity
            "real" => DATATYPES.INTEGER, // treat real as integer for simplicity (limited support)
            _ => DATATYPES.UNKNOWN
        };
    }
    /// <summary>
    /// Returns the string representation of the variable's value.
    /// </summary>
    /// <returns>The value as a string, or an empty string if null.</returns>
    public override string ToString() =>
        Convert.ToString(Value ?? string.Empty) ?? string.Empty;
    /// <summary>Backing field for the <see cref="Size"/> property.</summary>
    private int _size = 0;
    /// <summary>
    /// Gets or sets the size of the variable, typically for vector types.
    /// Setting the size for a STD_LOGIC_VECTOR initializes its value.
    /// </summary>
    /// <exception cref="IndexOutOfRangeException">Thrown if the assigned value's length does not match the size for non-port vectors.</exception>
    public int Size { get => _size; set{
        _size = value;
#if DEBUG
        bool isDebugPort = Name != null && (Name == "data_in" || Name == "data_out");
        if (isDebugPort)
            Console.WriteLine($"[Variable.Size setter] '{Name}' setting _size={value}, _dataType={_dataType}, _value={(object?)_value}");
#endif
        if (_dataType == DATATYPES.STD_LOGIC_VECTOR)
        {
            string arr = new('U', _size);
                if (_value == null)
                {
#if DEBUG
                    if (isDebugPort)
                        Console.WriteLine($"[Variable.Size setter] '{Name}' _value is null, setting Value to arr (length {arr.Length})");
#endif
                    Value = arr;
                }
                else
                {
                    var val = Convert.ToString(Value) == "System.Object" ? "U" : Convert.ToString(Value);
                    // Handle (others => 'X') aggregate pattern
                    if (val != null && val.StartsWith("(others=>"))
                    {
                        // Extract the fill character and expand to size
                        char fillChar = val.Contains("0") ? '0' : (val.Contains("1") ? '1' : 'U');
                        Value = new string(fillChar, value);
                        _size = value;
                    }
                    // Handle (concat:...) expression pattern - couldn't evaluate at parse time
                    else if (val != null && val.StartsWith("(concat:"))
                    {
                        // Use the declared size with undefined value (U)
                        Value = new string('U', value);
                        _size = value;
                    }
                    else if (value != 0)
                    {
                        if (val?.Length != value && !IsPort && val != "U")
                        {
                            // Adjust value to match declared size
                            if (val?.Length > value)
                            {
                                // Truncate
                                Value = val.Substring(val.Length - value);
                            }
                            else if (val?.Length < value)
                            {
                                // Pad with U
                                Value = val.PadLeft(value, 'U');
                            }
                            _size = value;
                        }
                        else
                        {
                            _size = val?.Length ?? value;
#if DEBUG
                            if (isDebugPort)
                                Console.WriteLine($"[Variable.Size setter] '{Name}' setting _size from val.Length={val?.Length} or value={value}, final _size={_size}");
#endif
                        }
                    }
                }
        }
#if DEBUG
        if (isDebugPort)
            Console.WriteLine($"[Variable.Size setter] '{Name}' FINAL _size={_size}");
#endif
    } }
    /// <summary>Backing field for the <see cref="Value"/> property.</summary>
    private object? _value = null;

    /// <summary>
    /// The object that stands for this one's value: itself, or — for a subprogram's formal or
    /// local, compiled once and run with a fresh activation per call (v3.2.2) — the object of
    /// the current activation (for a signal formal, the actual signal itself). An object bound
    /// to a run's store is still its own (the store only holds the value).
    /// </summary>
    public Variable Cell => CurrentCell is Variable bound ? bound.Cell : this;

    /// <summary>
    /// What holds this object's value while a run executes, and its index there: a subprogram body
    /// (its activations), for its formals, locals and loop parameters (v3.2.5 D7), or a design's
    /// objects (the run's store), for its ports, signals and process variables (D9); null for any
    /// other object, which holds its own value.
    /// </summary>
    public object? SlotOwner { get; set; }

    /// <summary>The slot of this object in its owner's activations (<see cref="SlotOwner"/>); -1 without an owner.</summary>
    public int SlotIndex { get; set; } = -1;

    /// <summary>
    /// The cell an owned object's value is in now (its body's current activation, or the store of the
    /// run executing on this thread), or null outside any: set once by the engine (v3.2.5 D7/D9;
    /// replaces binding each object to a cell).
    /// </summary>
    public static Func<Variable, IValueCell?>? SlotResolver { get; set; }

    // Where this object's value is now: a run's store cell, the current activation's cell of its slot, or none (its own).
    private IValueCell? CurrentCell => SlotOwner is not null ? SlotResolver?.Invoke(this) : null;

    /// <summary>
    /// The cell that holds this object's value now — the current run's store cell, or the current
    /// activation's cell of its slot — or null when it holds its own value (v3.2.5 D9).
    /// </summary>
    public IValueCell? ValueCell => CurrentCell;

    /// <summary>The value this object holds itself (its declared one): what a run's cell starts from.</summary>
    public object OwnValue => _value ?? new();

    /// <summary>
    /// Gets or sets the value of the variable (of its <see cref="Cell"/> when it forwards).
    /// </summary>
    public object Value
    {
        get => CurrentCell is { } cell ? cell.Value : _value ?? new();
        set
        {
            // An object cell applies its own type's rule; a store cell holds what this object would.
            var current = CurrentCell;
            if (current is Variable bound) { bound.Value = value; return; }
            object transformed;
            switch (_dataType)
            {
                case DATATYPES.STD_LOGIC:
                case DATATYPES.STD_LOGIC_VECTOR:
                    if (value == null)
                    {
                        transformed = "U";
                    }
                    // F-G-08 (2026-07-15): fast path — engine-driven writes
                    // land as already-clean strings. Avoid two allocations
                    // (Replace × 2) per assignment when the input has no
                    // quotes to strip. Falls back to the general path only
                    // for source-parsed literals like `"1010"` or `'1'`.
                    else if (value is string s)
                    {
                        if (s.Length == 0 || (s.IndexOf('"') < 0 && s.IndexOf('\'') < 0))
                            transformed = s;
                        else
                            transformed = s.Replace("\"", "").Replace("'", "");
                    }
                    else
                    {
                        transformed = value.ToString()?.Replace("\"", "").Replace("'", "") ?? throw new Exception("Malformed variable");
                    }
                    break;
                case DATATYPES.STRING:
                case DATATYPES.CHARACTER:
                    transformed = value is string text ? UnquoteText(text) : value;
                    break;
                default:
                    transformed = value;
                    break;
            }
            if (current is not null) { current.Value = transformed; return; }
            _value = transformed;
        }
    }
    /// <summary>
    /// The text of a string literal (<c>"a ""b"""</c> → <c>a "b"</c>) or a character literal
    /// (<c>'a'</c> → <c>a</c>); any other text is returned unchanged.
    /// </summary>
    public static string UnquoteText(string text)
    {
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"') return text[1..^1].Replace("\"\"", "\"");
        if (text.Length == 3 && text[0] == '\'' && text[2] == '\'') return text[1..2];
        return text;
    }

    /// <summary>
    /// Gets or sets whether this variable represents a port in an entity declaration.
    /// </summary>
    public bool IsPort { get; set; } = false;
    /// <summary>
    /// True when this row came from a <c>constant</c> declaration (architecture-
    /// local or package). Constants share storage with signals but must be
    /// excluded from VCD dumps because they never change over sim-time and
    /// waveform viewers should not carry them as $var entries.
    /// Audit F-G-03 (2026-07-09).
    /// </summary>
    public bool IsConstant { get; set; } = false;
    /// <summary>
    /// True when this row came from a <c>variable</c> (or <c>shared variable</c>) declaration:
    /// descriptive data the reader uses to give <c>x = e;</c> (which GHDL rejects) the
    /// assignment the object takes, <c>:=</c> (v3.2.5 I, rule 26).
    /// </summary>
    public bool IsVariableObject { get; set; }
    /// <summary>
    /// True when the declaration gives an explicit initial value (<c>:= …</c>, also a port
    /// default). Objects without one start at their type's LRM default (<c>T'left</c>); the
    /// didactic initial-value policy only seeds objects without one.
    /// </summary>
    public bool HasInitializer { get; set; }
    /// <summary>
    /// The bounds (low, high) of an integer subtype (<c>range -4 to 3</c>, <c>natural</c>),
    /// or null for an unconstrained integer or a non-integer object.
    /// </summary>
    public (long Low, long High)? ScalarRange { get; set; }
    /// <summary>
    /// Gets or sets the direction of the port (IN, OUT, INOUT, BUFFER).
    /// Only relevant when <see cref="IsPort"/> is true.
    /// </summary>
    public PortType PortType { get; set; } = PortType.IN;
    /// <summary>
    /// Initializes a new instance of the <see cref="Variable"/> class with a specified name.
    /// </summary>
    /// <param name="Name">The name of the variable.</param>
    public Variable(string Name){ this.Name = Name;}
    /// <summary>
    /// Initializes a new instance of the <see cref="Variable"/> class with an empty name.
    /// </summary>
    public Variable(){ this.Name = string.Empty;}
    /// <summary>
    /// Initializes a new instance of the <see cref="Variable"/> class with name, value, type, and optional size.
    /// </summary>
    /// <param name="Name">The name of the variable.</param>
    /// <param name="Value">The initial value.</param>
    /// <param name="Type">The VHDL data type.</param>
    /// <param name="Size">The size for vector types (default 0).</param>
    public Variable(string Name, object Value, DATATYPES Type, int Size = 0){
        this.Name = Name;
        this.Type = Type;
        this.Value = Value;
        this.Size = Size;
    }
    /// <summary>
    /// Allows implicit conversion from a string name to a Variable instance.
    /// </summary>
    /// <param name="Name">The variable name.</param>
    public static implicit operator Variable(string Name) => new(Name);
    /// <summary>
    /// Determines whether the specified object is equal to this variable by comparing names (case-insensitive).
    /// Supports comparison with other <see cref="Variable"/> instances or <see cref="string"/> names.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns>true if the names match (case-insensitive); otherwise, false.</returns>
    public override bool Equals(object? obj)
    {
        if(obj is Variable var)
            return var._nameLower == this._nameLower;
        if(obj is string varName)
            return varName.ToLowerInvariant() == this._nameLower;
        return false;
    }
    /// <summary>
    /// Serves as the default hash function.
    /// Returns a case-insensitive hash code to match the Equals behavior for VHDL identifiers.
    /// </summary>
    /// <returns>A hash code for the current object.</returns>
    public override int GetHashCode()
    {
        return this._nameLower.GetHashCode();
    }
    /// <summary>
    /// The single name comparison behind the operators: VHDL identifiers are
    /// case-insensitive (G74); two nulls are equal, a null and a name are not
    /// (so <c>v == null</c> means what it says).
    /// </summary>
    private static bool SameName(string? a, string? b) =>
        a is null || b is null ? a is null && b is null : string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Case-insensitive equality: string == Variable.</summary>
    public static bool operator ==(string p, Variable var) => SameName(p, var is null ? null : var.Name);
    /// <summary>Case-insensitive equality: Variable == string.</summary>
    public static bool operator ==(Variable var, string p) => SameName(var is null ? null : var.Name, p);
    /// <summary>Case-insensitive equality of two variables by name (like <see cref="Equals(object?)"/>).</summary>
    public static bool operator ==(Variable var, Variable comp) => SameName(var is null ? null : var.Name, comp is null ? null : comp.Name);
    /// <summary>Case-insensitive inequality of two variables by name.</summary>
    public static bool operator !=(Variable var, Variable comp) => !(var == comp);
    /// <summary>Case-insensitive inequality: string != Variable.</summary>
    public static bool operator !=(string p, Variable var) => !(p == var);
    /// <summary>Case-insensitive inequality: Variable != string.</summary>
    public static bool operator !=(Variable var, string p) => !(var == p);
}