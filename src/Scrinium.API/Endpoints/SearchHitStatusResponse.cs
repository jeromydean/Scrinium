namespace Scrinium.API.Endpoints;

/// <summary>A search hit's status (WORK-1).</summary>
/// <param name="Id">The status's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Category">Its category: <c>new</c>, <c>in_progress</c>, <c>done</c> or <c>canceled</c>.</param>
public sealed record SearchHitStatusResponse(Guid Id, string Name, string Category);