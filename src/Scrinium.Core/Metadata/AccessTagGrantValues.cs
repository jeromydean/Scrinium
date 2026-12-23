namespace Scrinium.Core.Metadata;

/// <summary>A grant as <c>AccessTagRuleChanged</c> records it (POC-5b).</summary>
/// <param name="Id">The grant's id.</param>
/// <param name="GroupToken">The group's token.</param>
/// <param name="Level"><c>read</c> or <c>write</c>.</param>
/// <param name="KeepReadAfterHandOff">Whether removing the tag leaves the group Read.</param>
/// <param name="Version">The grant's version.</param>
public sealed record AccessTagGrantValues(Guid Id, string GroupToken, string Level, bool KeepReadAfterHandOff, long Version);
