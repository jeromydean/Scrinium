namespace Scrinium.API.Endpoints;

/// <summary>A bundle's status in the inspector (WORK-1).</summary>
/// <param name="Id">The status's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Category">Its category: <c>new</c>, <c>in_progress</c>, <c>done</c> or <c>canceled</c>.</param>
/// <param name="Archived"><c>true</c> when archived: it stays here but can't be picked again.</param>
/// <param name="Since">When the document got it, or <c>null</c>.</param>
public sealed record BundleStatusResponse(Guid Id, string Name, string Category, bool Archived, DateTimeOffset? Since);