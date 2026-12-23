namespace Scrinium.API.Endpoints;

/// <summary>
/// The body of <c>DELETE /api/bundles/{id}/tags/{tagId}</c> (POC-5b): removing an Access tag may take the caller's
/// access with it.
/// </summary>
/// <param name="CallerLevel">The caller's level on the document afterwards (<c>read</c>, <c>write</c>, …), or <c>null</c> when they can no longer see it.</param>
/// <param name="CanUndo">Whether the caller may add the tag back.</param>
public sealed record TagRemovedResponse(string? CallerLevel, bool CanUndo);