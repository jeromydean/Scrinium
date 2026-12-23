namespace Scrinium.API.Endpoints;

/// <summary>One grant of an Access tag as the API sends it (POC-5b).</summary>
/// <param name="GroupId">The group's principal id.</param>
/// <param name="GroupName">The group's name.</param>
/// <param name="Level"><c>read</c> or <c>write</c>.</param>
/// <param name="KeepReadAfterHandOff">Whether removing the tag leaves the group Read.</param>
public sealed record AccessTagGrantResponse(Guid GroupId, string GroupName, string Level, bool KeepReadAfterHandOff);
