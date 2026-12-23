namespace Scrinium.Core.Interfaces;

/// <summary>Makes sure the live search index exists behind its alias and has the fields the search service writes and filters on.</summary>
public interface ISearchSchemaInitializer
{
  /// <summary>
  /// Creates the first concrete index and the alias when there is none; otherwise adds every missing field.
  /// Throws <see cref="Search.SearchMappingOutOfDateException"/> when a field exists with another definition
  /// (only a rebuild fixes it), and <see cref="InvalidOperationException"/> when a concrete index has the
  /// alias's name (a dev stack from before the alias: reset it).
  /// </summary>
  Task EnsureSchemaAsync(CancellationToken ct = default);
}