namespace Scrinium.API.Endpoints;

/// <summary>One grant in an Access tag request (POC-5b).</summary>
/// <param name="GroupId">The group's principal id.</param>
/// <param name="Level"><c>read</c> or <c>write</c>.</param>
/// <param name="KeepReadAfterHandOff">Whether removing the tag leaves the group Read (default no).</param>
public sealed record AccessTagGrantRequest(Guid? GroupId, string? Level, bool KeepReadAfterHandOff = false);
