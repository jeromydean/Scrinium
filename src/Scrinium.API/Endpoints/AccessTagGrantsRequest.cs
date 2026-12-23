namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>PUT /api/admin/access-tags/{id}/grants</c> (POC-5b): the tag's grants, replacing the current ones.</summary>
/// <param name="Grants">1 to 5 grants, one per group.</param>
public sealed record AccessTagGrantsRequest(IReadOnlyList<AccessTagGrantRequest>? Grants);
