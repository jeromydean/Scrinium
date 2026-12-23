namespace Scrinium.API.Endpoints;

/// <summary>
/// The body of <c>POST /api/admin/tags</c> (all but the description required) and <c>PATCH /api/admin/tags/{id}</c>
/// (a field left out or <c>null</c> stays as it is; an empty description clears it).
/// </summary>
/// <param name="Name">The name, 1 to 50 characters.</param>
/// <param name="Color">A palette colour's name, e.g. <c>teal</c>.</param>
/// <param name="Description">The description, up to 200 characters.</param>
public sealed record TagRequest(string? Name, string? Color, string? Description);