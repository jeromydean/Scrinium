namespace Scrinium.Client.Api;

/// <summary>A grant as the Access tags page sends it (POC-5b).</summary>
/// <param name="GroupId">The group.</param>
/// <param name="Level"><c>read</c> or <c>write</c>.</param>
/// <param name="KeepReadAfterHandOff">Whether removing the tag leaves the group Read.</param>
public sealed record AccessTagGrantChange(Guid GroupId, string Level, bool KeepReadAfterHandOff);
