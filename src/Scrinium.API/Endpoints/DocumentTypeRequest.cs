namespace Scrinium.API.Endpoints;

/// <summary>
/// The body of <c>POST /api/admin/document-types</c> (the name required) and <c>PATCH /api/admin/document-types/{id}</c>
/// (a field left out or <c>null</c> stays as it is; an empty description clears it).
/// </summary>
/// <param name="Name">The name, 1 to 80 characters.</param>
/// <param name="Description">The description, up to 200 characters.</param>
/// <param name="StatusIds">The type's statuses in order, at most 20 (WORK-1); the first is the starting status. An empty list removes them all.</param>
public sealed record DocumentTypeRequest(string? Name, string? Description, IReadOnlyList<Guid>? StatusIds = null);