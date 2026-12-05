namespace Parser.Models;

/// <summary>
/// Where an object's value lives while a run executes (v3.2.5 D1, D9): a call's cell (for a signal
/// formal, the actual object itself) or a run's store cell, found through
/// <see cref="Variable.SlotResolver"/>; the parsed objects stay the design's description.
/// </summary>
public interface IValueCell
{
    /// <summary>The value held now.</summary>
    object Value { get; set; }
}
