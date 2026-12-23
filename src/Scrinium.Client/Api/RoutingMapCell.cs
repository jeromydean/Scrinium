namespace Scrinium.Client.Api;

/// <summary>One cell of the routing map (POC-5b).</summary>
/// <param name="GroupId">The group (row).</param>
/// <param name="TagId">The Access tag (column).</param>
/// <param name="Adds">Whether the group may add the tag without Manage.</param>
/// <param name="Removes">Whether the group may remove it without Manage.</param>
/// <param name="Gets"><c>read</c> or <c>write</c> while the tag is on, or <c>null</c>.</param>
/// <param name="KeepsRead">Whether the group keeps Read after the tag is removed.</param>
public sealed record RoutingMapCell(Guid GroupId, Guid TagId, bool Adds, bool Removes, string? Gets, bool KeepsRead);
