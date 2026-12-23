namespace Scrinium.API.Endpoints;

/// <summary>One cell of the routing map (POC-5b): what a group may do with an Access tag and what the tag gives it.</summary>
/// <param name="GroupId">The group.</param>
/// <param name="TagId">The Access tag.</param>
/// <param name="Adds">Whether the group may add the tag without Manage.</param>
/// <param name="Removes">Whether the group may remove the tag without Manage.</param>
/// <param name="Gets"><c>read</c> or <c>write</c> while the tag is on, or <c>null</c>.</param>
/// <param name="KeepsRead">Whether the group keeps Read after the tag is removed.</param>
public sealed record RoutingMapCellResponse(Guid GroupId, Guid TagId, bool Adds, bool Removes, string? Gets, bool KeepsRead);
