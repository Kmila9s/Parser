namespace Parser.Models;

/// <summary>
/// Where an object's value lives while it is bound (v3.2.5 D1): another object (a subprogram
/// formal bound to its actual, v3.2.2) or a run's value store, so each run of a design starts
/// from the declared values and the parsed objects stay the design's description.
/// </summary>
public interface IValueCell
{
    /// <summary>The value held now.</summary>
    object Value { get; set; }
}
