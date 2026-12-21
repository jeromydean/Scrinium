namespace Scrinium.SearchBenchmark.Queries;

/// <summary>The ways of filtering search results by ACL that SEARCH-7 compares (D8, plus D from review question 4).</summary>
public enum AclVariant
{
  /// <summary>A: join every sheet to its bundle document, which holds the tokens (today).</summary>
  BundleJoin,

  /// <summary>B: sheets carry their container id; the request lists the user's containers, plus override tokens.</summary>
  ContainerIds,

  /// <summary>C: the bundle's tokens copied onto every sheet.</summary>
  SheetTokens,

  /// <summary>D: join every sheet to its container's document, which holds the tokens, plus override tokens.</summary>
  ContainerJoin,

  /// <summary>
  /// E: C's index, but each group token is its own cached clause (<c>filter(…)</c>), shared by every
  /// user holding it; only the user token is matched per request.
  /// </summary>
  SheetTokensCached,

  /// <summary>
  /// F: B's index, but each container and each override group token is its own cached clause
  /// (<c>filter(…)</c>), shared by every user; only the user token is matched per request.
  /// </summary>
  ContainerIdsCached,
}