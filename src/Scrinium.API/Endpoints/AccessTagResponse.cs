namespace Scrinium.API.Endpoints;

/// <summary>
/// An active Access tag as <c>GET /api/access-tags</c> returns it to any signed-in caller (POC-5b): what it grants, for
/// the shield's tooltip and the upload strip's notice, and whether the caller's groups may add or remove it by
/// delegation (on a document, <c>TagChangePolicy</c> also counts Read and Manage).
/// </summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Color">Its colour's name.</param>
/// <param name="Description">Its description, or <c>null</c>.</param>
/// <param name="Grants">Its grants.</param>
/// <param name="MayAdd">Whether one of the caller's groups may add it by delegation.</param>
/// <param name="MayRemove">Whether one of the caller's groups may remove it by delegation.</param>
public sealed record AccessTagResponse(Guid Id, string Name, string Color, string? Description, IReadOnlyList<AccessTagGrantResponse> Grants, bool MayAdd, bool MayRemove);
