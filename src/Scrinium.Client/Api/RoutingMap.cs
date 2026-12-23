namespace Scrinium.Client.Api;

/// <summary>The routing map (<c>GET /api/admin/access-tags/routing-map</c>, POC-5b): groups × active Access tags.</summary>
/// <param name="Groups">The rows, by name.</param>
/// <param name="Tags">The columns, by name.</param>
/// <param name="Cells">The non-empty cells.</param>
public sealed record RoutingMap(IReadOnlyList<GroupRef> Groups, IReadOnlyList<TagSummary> Tags, IReadOnlyList<RoutingMapCell> Cells);
