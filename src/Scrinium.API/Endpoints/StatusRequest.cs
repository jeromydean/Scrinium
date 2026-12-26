namespace Scrinium.API.Endpoints;

/// <summary>
/// The body of <c>POST /api/admin/statuses</c> (name and category required) and <c>PATCH /api/admin/statuses/{id}</c>
/// (a field left out or <c>null</c> stays as it is; an empty description clears it).
/// </summary>
/// <param name="Name">The name, 1 to 80 characters.</param>
/// <param name="Description">The description, up to 200 characters.</param>
/// <param name="Category"><c>new</c>, <c>in_progress</c>, <c>done</c> or <c>canceled</c>.</param>
public sealed record StatusRequest(string? Name, string? Description, string? Category);