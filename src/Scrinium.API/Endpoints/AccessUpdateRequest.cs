namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>PUT /api/bundles/{id}/access</c>.</summary>
/// <param name="Entries">Every direct row a person sets: direct rows from people that aren't listed are removed.</param>
/// <param name="Remove">Principals whose direct rows from other sources (upload defaults) to remove.</param>
/// <param name="RemoveRows">Ids of rows to remove, for hand-off rows (POC-5b); naming a tag grant row refuses the edit (remove the tag instead).</param>
public sealed record AccessUpdateRequest(IReadOnlyList<AccessEntryRequest>? Entries, IReadOnlyList<Guid>? Remove, IReadOnlyList<Guid>? RemoveRows = null);
