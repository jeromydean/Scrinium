namespace Scrinium.Core.Models;

/// <summary>Where an upload stands, as its uploader sees it.</summary>
public enum IngestionState
{
  /// <summary>Accepted; its file is still being processed and its sheets don't exist yet.</summary>
  Processing,

  /// <summary>Its sheets are in the bundle.</summary>
  Ready,

  /// <summary>Processing gave up.</summary>
  Failed,
}