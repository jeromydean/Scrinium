namespace Scrinium.Core.Models;

/// <summary>
/// The outcome of reading a bundle's sheets: <see cref="Found"/>, <see cref="NotFound"/> or
/// <see cref="NotABundle"/>. A bundle the caller may not see is <see cref="NotFound"/>, so ids can't be probed.
/// </summary>
public abstract record BundleSheetsResult
{
  private BundleSheetsResult() { }

  /// <summary>The caller may see the bundle.</summary>
  /// <param name="Bundle">The bundle's sheets.</param>
  public sealed record Found(BundleSheets Bundle) : BundleSheetsResult;

  /// <summary>No sheet has the id, or the caller may not see its bundle.</summary>
  public sealed record NotFound : BundleSheetsResult;

  /// <summary>The id names a child sheet whose bundle the caller may see; a bundle id is a root's id.</summary>
  public sealed record NotABundle : BundleSheetsResult;
}