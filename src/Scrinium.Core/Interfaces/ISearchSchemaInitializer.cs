namespace Scrinium.Core.Interfaces;

/// <summary>Makes sure the search index has the fields the search service writes and filters on.</summary>
public interface ISearchSchemaInitializer
{
  /// <summary>
  /// Adds every missing field. Throws <see cref="InvalidOperationException"/> when a field already
  /// exists with a different definition (the index must then be cleared and rebuilt).
  /// </summary>
  Task EnsureSchemaAsync(CancellationToken ct = default);
}