using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Security;

/// <summary>One grant of an <see cref="AccessTagRule"/>.</summary>
/// <param name="Id">The grant's id (the <c>SourceRuleId</c> of its ACL rows).</param>
/// <param name="GroupToken">The group's principal token.</param>
/// <param name="GroupName">The group's display name.</param>
/// <param name="Level">Read or Write.</param>
/// <param name="KeepReadAfterHandOff">Whether removing the tag leaves the group Read.</param>
public sealed record AccessTagRuleGrant(Identity Id, string GroupToken, string GroupName, AccessLevel Level, bool KeepReadAfterHandOff);