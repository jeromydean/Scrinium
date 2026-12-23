namespace Scrinium.Core.Security;

/// <summary>A grant as an Access administrator sets it (POC-5b): a group, a level and "keep Read after hand-off".</summary>
/// <param name="GroupToken">The group's principal token.</param>
/// <param name="Level">Read or Write.</param>
/// <param name="KeepReadAfterHandOff">Whether removing the tag leaves the group Read.</param>
public sealed record AccessTagGrantSpec(string GroupToken, AccessLevel Level, bool KeepReadAfterHandOff);
