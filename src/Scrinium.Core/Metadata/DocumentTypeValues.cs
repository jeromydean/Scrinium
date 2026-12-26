namespace Scrinium.Core.Metadata;

/// <summary>A document type's values as its events record them (POC-5). Two are equal when their statuses are the same in the same order.</summary>
/// <param name="Name">The name.</param>
/// <param name="Description">The description, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived.</param>
/// <param name="StatusIds">The type's statuses in order (WORK-1).</param>
public sealed record DocumentTypeValues(string Name, string? Description, bool Archived, IReadOnlyList<Guid> StatusIds)
{
  /// <inheritdoc />
  public bool Equals(DocumentTypeValues? other) =>
    other is not null
    && string.Equals(Name, other.Name, StringComparison.Ordinal)
    && string.Equals(Description, other.Description, StringComparison.Ordinal)
    && Archived == other.Archived
    && StatusIds.SequenceEqual(other.StatusIds);

  /// <inheritdoc />
  public override int GetHashCode() => HashCode.Combine(Name, Description, Archived, StatusIds.Count);
}