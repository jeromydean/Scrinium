namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>GET /api/admin/access-tags/{id}/impact</c> (POC-5b), shown before a grant change is saved.</summary>
/// <param name="Documents">How many documents carry the tag, whatever the caller may see.</param>
public sealed record AccessTagImpactResponse(int Documents);
