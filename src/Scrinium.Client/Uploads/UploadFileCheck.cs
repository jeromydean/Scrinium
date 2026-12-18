namespace Scrinium.Client.Uploads;

/// <summary>The result of <see cref="UploadFileRules.Check"/>: a content type to send, or why the file is refused.</summary>
/// <param name="ContentType">The media type to send, or <c>null</c> when the file is refused.</param>
/// <param name="Error">The sentence shown for a refused file, or <c>null</c> when it may be sent.</param>
public sealed record UploadFileCheck(string? ContentType, string? Error)
{
  /// <summary><c>true</c> when the file may be sent.</summary>
  public bool IsAllowed => ContentType is not null;

  /// <summary>A file that may be sent with <paramref name="contentType"/>.</summary>
  public static UploadFileCheck Allowed(string contentType) => new(contentType, null);

  /// <summary>A refused file.</summary>
  public static UploadFileCheck Refused(string errorMessage) => new(null, errorMessage);
}