using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Reads bundles and sheet renditions for a caller. A sheet's access is its bundle's ACL; a caller who
/// may not see a bundle is told it does not exist.
/// </summary>
public interface IBundleReader
{
  /// <summary>Returns a bundle's sheets ordered by position.</summary>
  /// <param name="bundleId">The bundle id.</param>
  /// <param name="callerTokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the read.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<BundleSheetsResult> GetSheetsAsync(Identity bundleId, IReadOnlyList<string> callerTokens, CancellationToken ct = default);

  /// <summary>Opens one rendition of a sheet's page. Access is checked before storage is touched.</summary>
  /// <param name="sheetId">The sheet.</param>
  /// <param name="kind">The rendition to open.</param>
  /// <param name="callerTokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the read.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<RenditionResult> OpenRenditionAsync(Identity sheetId, RenditionKind kind, IReadOnlyList<string> callerTokens, CancellationToken ct = default);
}