namespace Scrinium.Client.Api;

/// <summary>A document's status (WORK-1).</summary>
/// <param name="Id">The status's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Category">One of <see cref="StatusCategories"/>.</param>
/// <param name="Archived"><c>true</c> when the status is archived.</param>
/// <param name="Since">When the document got it, or <c>null</c>.</param>
public sealed record BundleStatus(Guid Id, string Name, string Category, bool Archived = false, DateTimeOffset? Since = null);