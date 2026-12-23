using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Security;

/// <summary>The outcome of <see cref="AclEdit.Apply"/>: the new rows, or why the edit was refused.</summary>
/// <param name="Entries">The bundle's rows after the edit; empty when <paramref name="Error"/> is set.</param>
/// <param name="Error">Why the edit was refused, or <c>null</c>.</param>
/// <param name="TagId">For <see cref="AclEditError.FromTag"/>, the Access tag whose row the edit tried to change.</param>
public sealed record AclEditResult(IReadOnlyList<AccessEntry> Entries, AclEditError? Error, Identity? TagId = null)
{
  /// <summary>A refused edit.</summary>
  public static AclEditResult Failed(AclEditError error, Identity? tagId = null) => new([], error, tagId);
}
