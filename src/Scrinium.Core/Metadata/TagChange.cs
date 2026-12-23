namespace Scrinium.Core.Metadata;

/// <summary>A change to a document's tags that <see cref="TagChangePolicy"/> decides on (POC-5).</summary>
public enum TagChange
{
  /// <summary>Adding the tag.</summary>
  Add,

  /// <summary>Removing the tag.</summary>
  Remove,
}