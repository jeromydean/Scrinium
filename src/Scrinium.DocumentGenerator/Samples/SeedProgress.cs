namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// How far a seed run got (TEST-5), so an interrupted or extended run continues where it stopped. Written by
/// <see cref="ISeedProgressStore"/> after each accepted upload.
/// </summary>
/// <param name="Seed">The set's seed.</param>
/// <param name="ScanShare">The scan share the documents were made with.</param>
/// <param name="LastNumber">The highest document number whose upload, and every earlier one, was accepted.</param>
/// <param name="Bundles">How many bundles documents 1 to <paramref name="LastNumber"/> made.</param>
/// <param name="FirstBundleId">The bundle document 1 made; when it no longer exists the progress is stale.</param>
/// <param name="LastGroup">The bundle group of document <paramref name="LastNumber"/>, which the next document may append to.</param>
/// <param name="LastGroupBundleId">That group's bundle.</param>
/// <param name="Started">
/// The highest document number whose upload was started. Uploads after <paramref name="LastNumber"/> may have been
/// accepted when the run was interrupted, so a resumed run uploads them again and can make their bundles twice.
/// </param>
/// <param name="Baseline">Sample bundles that were already indexed when a forced run began; the index check counts them too.</param>
/// <param name="ExtraBundles">The most bundles that interruptions so far may have made twice.</param>
/// <param name="Fast">Whether the documents were made as a fast set (one-page text PDFs in the background).</param>
/// <param name="SpreadDays">Over how many days the upload dates are spread; 0 when they are the real ones.</param>
/// <param name="LastGroupUploadedAt">The spread upload time of <paramref name="LastGroup"/>'s first document, which its later ones follow.</param>
/// <param name="PendingDates">The accepted uploads whose spread dates aren't written yet, or <c>null</c>.</param>
/// <param name="RebuildDue">Whether dates were written that the search index hasn't learnt from a rebuild yet.</param>
public sealed record SeedProgress(
  int Seed,
  double ScanShare,
  int LastNumber,
  int Bundles,
  Guid FirstBundleId,
  int LastGroup,
  Guid LastGroupBundleId,
  int Started = 0,
  long Baseline = 0,
  int ExtraBundles = 0,
  bool Fast = false,
  int SpreadDays = 0,
  DateTimeOffset? LastGroupUploadedAt = null,
  IReadOnlyList<PendingUploadDate>? PendingDates = null,
  bool RebuildDue = false)
{
  /// <summary>Whether a run was stopped before all dates were written and indexed.</summary>
  public bool DatesUnfinished => RebuildDue || PendingDates is { Count: > 0 };
}