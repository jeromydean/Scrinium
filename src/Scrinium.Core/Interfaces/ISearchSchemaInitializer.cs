namespace Scrinium.Core.Interfaces;

/// <summary>Makes sure the search index has the fields the search service writes and filters on.</summary>
public interface ISearchSchemaInitializer
{
  /// <summary>
  /// Adds every missing field type and field. Throws <see cref="InvalidOperationException"/> when one
  /// already exists with a different definition (the index must then be rebuilt with <see cref="ResetAsync"/>).
  /// </summary>
  Task EnsureSchemaAsync(CancellationToken ct = default);

  /// <summary>
  /// Deletes every document, then makes the schema match exactly: adds what's missing, replaces what
  /// differs and deletes retired fields. The index is empty afterwards and must be re-indexed.
  /// </summary>
  Task ResetAsync(CancellationToken ct = default);
}