namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// Changes the upload dates of finished uploads in the local dev database (UI-23a). The server alone sets the upload
/// date and offers no way to change it; this exists only so the sample set has a history.
/// </summary>
public interface IUploadDateStore
{
  /// <summary>
  /// Moves each upload to its new time, all in one transaction: its sheets, its job and the job's events, by the same
  /// amount. Writing the same change again does nothing; an unknown job is skipped.
  /// </summary>
  Task WriteAsync(IReadOnlyList<UploadDateChange> changes, CancellationToken cancellationToken);
}