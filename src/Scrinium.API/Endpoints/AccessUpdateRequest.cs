namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>PUT /api/bundles/{id}/access</c>.</summary>
/// <param name="Entries">Every entry a person sets: entries from people that aren't listed are removed.</param>
/// <param name="Remove">Principals whose entries from other sources (upload defaults, rules) to remove.</param>
public sealed record AccessUpdateRequest(IReadOnlyList<AccessEntryRequest>? Entries, IReadOnlyList<Guid>? Remove);