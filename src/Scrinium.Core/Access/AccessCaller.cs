using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Access;

/// <summary>Who reads or changes a bundle's ACL.</summary>
/// <param name="PrincipalId">The caller's principal; recorded on the entries they change.</param>
/// <param name="Tokens">The caller's tokens, checked against the bundle's entries.</param>
/// <param name="ManageAny">Whether the caller has <c>access.manage-any</c> (repair any bundle's ACL).</param>
public sealed record AccessCaller(Identity PrincipalId, IReadOnlyList<string> Tokens, bool ManageAny);