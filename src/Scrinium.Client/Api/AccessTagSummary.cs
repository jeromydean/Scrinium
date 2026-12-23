namespace Scrinium.Client.Api;

/// <summary>An active Access tag as <c>GET /api/access-tags</c> gives it to every signed-in user (POC-5b).</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Color">Its colour's name.</param>
/// <param name="Description">What it is for, or <c>null</c>.</param>
/// <param name="Grants">What it grants while it is on a document.</param>
/// <param name="MayAdd">Whether the caller's groups may add it (by delegation; Manage on a document always may).</param>
/// <param name="MayRemove">Whether the caller's groups may remove it (by delegation): it is "routed to" them.</param>
public sealed record AccessTagSummary(Guid Id, string Name, string Color, string? Description, IReadOnlyList<AccessTagGrant> Grants, bool MayAdd, bool MayRemove);