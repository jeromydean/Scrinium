namespace Scrinium.Client.Api;

/// <summary>A document status from <c>GET /api/statuses</c> (WORK-1).</summary>
/// <param name="Id">The status's id.</param>
/// <param name="Name">Its name, e.g. "Approved".</param>
/// <param name="Description">What it means, or <c>null</c>.</param>
/// <param name="Category">One of <see cref="StatusCategories"/>.</param>
/// <param name="Archived"><c>true</c> when archived: it can't be picked any more but is still on its documents.</param>
public sealed record StatusSummary(Guid Id, string Name, string? Description, string Category, bool Archived);