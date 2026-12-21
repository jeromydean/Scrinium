namespace Scrinium.Client.Api;

/// <summary>Where the server is with an accepted upload.</summary>
public enum UploadProcessingState
{
  /// <summary>The server is still making the sheets.</summary>
  Processing,

  /// <summary>The sheets are in the bundle.</summary>
  Ready,

  /// <summary>The server gave up on the file.</summary>
  Failed,
}