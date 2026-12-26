namespace Scrinium.Client.Api;

/// <summary>The status on a search hit (WORK-1).</summary>
/// <param name="Id">The status's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Category">One of <see cref="StatusCategories"/>.</param>
public sealed record HitStatus(Guid Id, string Name, string Category);