namespace Scrinium.Core.Metadata;

/// <summary>The outcome of a change to a bundle's properties or tags (POC-5).</summary>
public enum BundleEditStatus
{
  /// <summary>Saved, or nothing needed to change.</summary>
  Ok,

  /// <summary>The bundle doesn't exist or the caller can't see it (never told apart).</summary>
  NotFound,

  /// <summary>The caller sees the bundle but may not make the change (see the reason).</summary>
  Forbidden,

  /// <summary>The version the save started from is no longer the stored one; the result carries the current properties.</summary>
  Conflict,

  /// <summary>A value was refused: an invalid title, an unknown or archived type, or an archived tag to add.</summary>
  Invalid,

  /// <summary>The tag doesn't exist.</summary>
  TagNotFound,
}