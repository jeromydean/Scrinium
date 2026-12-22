namespace Scrinium.Client.Planned;

/// <summary>
/// A part of the target design that isn't built yet and is shown disabled (UI-28). Every one names the
/// open PLAN items that will build it; nothing is shown without one.
/// </summary>
/// <param name="Name">What the part is called, e.g. "Save this search".</param>
/// <param name="Description">One sentence on what it will do, e.g. "Save the query and filters to run again".</param>
/// <param name="PlanIds">The PLAN items that build it, e.g. <c>SEARCH-18</c>; at least one.</param>
public sealed record PlannedFeature(string Name, string Description, IReadOnlyList<string> PlanIds)
{
  /// <summary>The PLAN items as one text, e.g. "LATER-1, UI-22".</summary>
  public string PlanIdText => string.Join(", ", PlanIds);

  /// <summary>
  /// The tooltip, e.g. "Coming soon: Save this search (SEARCH-18)" and the description on a second line.
  /// </summary>
  public string ToolTip => $"Coming soon: {Name} ({PlanIdText})\n{Description}";

  /// <summary>The accessible name, e.g. "Save this search, coming soon".</summary>
  public string AccessibleName => $"{Name}, coming soon";

  /// <summary>The heading of a planned panel section, in the label style's capitals, e.g. "SAVED SEARCHES".</summary>
  public string Heading => Name.ToUpperInvariant();
}