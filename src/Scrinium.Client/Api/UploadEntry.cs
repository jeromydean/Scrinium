namespace Scrinium.Client.Api;

/// <summary>One upload as <c>GET /api/uploads</c> lists it (UI-20).</summary>
/// <param name="JobId">The upload's ingestion job.</param>
/// <param name="BundleId">The bundle the upload goes into.</param>
/// <param name="DocumentNumber">The bundle's document number, or <c>null</c> when the bundle is gone.</param>
/// <param name="FileName">The uploaded file's name; <c>null</c> when <paramref name="CanRead"/> is <c>false</c>.</param>
/// <param name="ContentType">The uploaded file's content type.</param>
/// <param name="SizeBytes">The uploaded file's size.</param>
/// <param name="PageCount">The number of pages, once known.</param>
/// <param name="Converted"><c>true</c> when the file is converted to PDF first.</param>
/// <param name="UploadedAt">When the file was received.</param>
/// <param name="UploadedBy">"you" or "someone else".</param>
/// <param name="State">"processing", "ready" or "failed".</param>
/// <param name="Stage">The stage chip the upload is at (or failed at), e.g. "OCR"; <c>null</c> when done.</param>
/// <param name="Stages">The stage chips in order.</param>
/// <param name="Progress">Pages done of the current stage, e.g. OCR; <c>null</c> when not reported.</param>
/// <param name="Error">For a failed upload, a sentence that can be shown to the user.</param>
/// <param name="Indexed"><c>true</c> once the upload is searchable.</param>
/// <param name="CanRetry"><c>true</c> when the user may retry it.</param>
/// <param name="CanRead">Whether the caller may read the bundle; without it the API hides the file name.</param>
public sealed record UploadEntry(
  Guid JobId,
  Guid BundleId,
  long? DocumentNumber,
  string? FileName,
  string ContentType,
  long SizeBytes,
  int? PageCount,
  bool Converted,
  DateTimeOffset UploadedAt,
  string UploadedBy,
  string State,
  string? Stage,
  IReadOnlyList<UploadStage> Stages,
  UploadProgress? Progress,
  string? Error,
  bool Indexed,
  bool CanRetry,
  bool CanRead = true)
{
  /// <summary><see cref="State"/> for an upload being processed.</summary>
  public const string ProcessingState = "processing";

  /// <summary><see cref="State"/> for a finished upload.</summary>
  public const string ReadyState = "ready";

  /// <summary><see cref="State"/> for a failed upload.</summary>
  public const string FailedState = "failed";

  /// <summary><see cref="UploadedBy"/> for the user's own upload.</summary>
  public const string You = "you";

  /// <summary>What stands in for the file name of an upload the caller can't read.</summary>
  public const string HiddenFileName = "No access to this document";

  /// <summary>The file name to show: the real one, or <see cref="HiddenFileName"/>.</summary>
  public string DisplayFileName => FileName ?? HiddenFileName;
}