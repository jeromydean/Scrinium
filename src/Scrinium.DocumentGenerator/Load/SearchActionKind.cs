namespace Scrinium.DocumentGenerator.Load;

/// <summary>What a simulated user searches for (ADMIN-4).</summary>
public enum SearchActionKind
{
  /// <summary>One word of the sample set's topics, services or drugs.</summary>
  Word,

  /// <summary>One of the sample set's planted searches.</summary>
  Expected,

  /// <summary>Two such words.</summary>
  TwoWords,

  /// <summary>The marker word, which every sample document has.</summary>
  Marker,

  /// <summary>Nothing: every document, newest first.</summary>
  Browse,
}