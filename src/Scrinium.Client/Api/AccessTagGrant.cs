namespace Scrinium.Client.Api;

/// <summary>One grant of an Access tag (POC-5b): while the tag is on a document, the group has the level.</summary>
/// <param name="GroupId">The group.</param>
/// <param name="GroupName">Its name.</param>
/// <param name="Level"><c>read</c> or <c>write</c>.</param>
/// <param name="KeepReadAfterHandOff">Whether removing the tag leaves the group Read.</param>
public sealed record AccessTagGrant(Guid GroupId, string GroupName, string Level, bool KeepReadAfterHandOff);
