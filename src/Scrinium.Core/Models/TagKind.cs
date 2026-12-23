namespace Scrinium.Core.Models;

/// <summary>A tag's kind (POC-5 decision 11, POC-5b): fixed when the tag is created and never converted.</summary>
public enum TagKind
{
  /// <summary>A Tag: organizes documents and never affects access. Anyone with Write creates one while tagging; Records managers keep the list.</summary>
  Tag = 1,

  /// <summary>An Access tag: grants its groups Read or Write while on a document, with per-tag delegation. Access administrators create them.</summary>
  Access = 2,
}
