namespace Scrinium.Core.Security;

/// <summary>The outcome of <see cref="AclEdit.Apply"/>: the new entries, or why the edit was refused.</summary>
/// <param name="Entries">The bundle's entries after the edit; empty when <paramref name="Error"/> is set.</param>
/// <param name="Error">Why the edit was refused, or <c>null</c>.</param>
public sealed record AclEditResult(IReadOnlyList<AccessEntry> Entries, AclEditError? Error)
{
  /// <summary>A refused edit.</summary>
  public static AclEditResult Failed(AclEditError error) => new([], error);
}