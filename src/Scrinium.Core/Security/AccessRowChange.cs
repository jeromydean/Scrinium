namespace Scrinium.Core.Security;

/// <summary>A bundle's ACL rows after a change, with the rows added and removed (a level change counts as both).</summary>
/// <param name="Entries">All rows after the change.</param>
/// <param name="Added">Rows that are new or changed.</param>
/// <param name="Removed">Rows that are gone or changed (as they were).</param>
public sealed record AccessRowChange(IReadOnlyList<AccessEntry> Entries, IReadOnlyList<AccessEntry> Added, IReadOnlyList<AccessEntry> Removed)
{
  /// <summary>Whether any row changed.</summary>
  public bool Changed => Added.Count > 0 || Removed.Count > 0;
}