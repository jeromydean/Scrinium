namespace Scrinium.Client.Api;

/// <summary>One file type group's count in <see cref="SearchFacets"/> (UI-46).</summary>
/// <param name="Group">The group's key (<see cref="SearchFileTypeGroup.Key"/>).</param>
/// <param name="Count">How many documents have a file of any of the group's types, each counted once.</param>
public sealed record FacetFileTypeGroup(string Group, long Count);