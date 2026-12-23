namespace Scrinium.API.Endpoints;

/// <summary>
/// The body of <c>GET /api/admin/access-tags/routing-map</c> (POC-5b): the groups named in any active Access tag's grants or
/// delegation (by name) × the active Access tags (by name), with a cell for each pair where the group appears.
/// </summary>
/// <param name="Groups">The rows.</param>
/// <param name="Tags">The columns.</param>
/// <param name="Cells">The non-empty cells.</param>
public sealed record RoutingMapResponse(IReadOnlyList<GroupNameResponse> Groups, IReadOnlyList<TagResponse> Tags, IReadOnlyList<RoutingMapCellResponse> Cells);
