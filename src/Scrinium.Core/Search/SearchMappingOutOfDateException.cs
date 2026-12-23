namespace Scrinium.Core.Search;

/// <summary>
/// The live search index has a field the code defines differently (ADMIN-1). OpenSearch can't change a field's type,
/// so only a rebuild fixes it; until then the indexer holds back its writes.
/// </summary>
public sealed class SearchMappingOutOfDateException : InvalidOperationException
{
  /// <summary>Creates the exception.</summary>
  public SearchMappingOutOfDateException()
  {
  }

  /// <summary>Creates the exception with a message.</summary>
  public SearchMappingOutOfDateException(string message)
    : base(message)
  {
  }

  /// <summary>Creates the exception with a message and its cause.</summary>
  public SearchMappingOutOfDateException(string message, Exception innerException)
    : base(message, innerException)
  {
  }

  /// <summary>The field that differs, when known.</summary>
  public string? Field { get; init; }
}