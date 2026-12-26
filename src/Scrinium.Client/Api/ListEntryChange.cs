namespace Scrinium.Client.Api;

/// <summary>
/// What to create or change on a list entry (POC-5). On a change, a field left <c>null</c> stays as it is and an empty
/// description clears it. Document types ignore <see cref="Color"/>.
/// </summary>
/// <param name="Name">The name.</param>
/// <param name="Color">A tag's palette colour name, e.g. <c>teal</c>.</param>
/// <param name="Description">The description; empty clears it.</param>
/// <param name="Category">A status's category (WORK-1), one of <see cref="StatusCategories"/>; the other lists ignore it.</param>
/// <param name="StatusIds">A document type's statuses in order (WORK-1), or <c>null</c> to keep them; the other lists ignore it.</param>
public sealed record ListEntryChange(string? Name, string? Color, string? Description, string? Category = null, IReadOnlyList<Guid>? StatusIds = null);