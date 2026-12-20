namespace Scrinium.Core.Models;

/// <summary>
/// The outcome of reading a bundle's sheets: <see cref="Found"/> or <see cref="NotFound"/>. A bundle the
/// caller may not see is <see cref="NotFound"/>, so ids can't be probed.
/// </summary>
public abstract record BundleSheetsResult
{
  private BundleSheetsResult() { }

  /// <summary>The caller may see the bundle.</summary>
  /// <param name="Bundle">The bundle's sheets.</param>
  public sealed record Found(BundleSheets Bundle) : BundleSheetsResult;

  /// <summary>No bundle has the id, or the caller may not see it.</summary>
  public sealed record NotFound : BundleSheetsResult;
}