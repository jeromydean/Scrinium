using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// Solr document ids in the compositeId form <c>prefix!rest</c>, with the bundle id as the prefix, so
/// that in SolrCloud a bundle's documents all land on one shard (the bundle join, the collapse and the
/// facet counts need that). A standalone core treats the id as an ordinary string.
/// </summary>
public static class SolrDocumentIds
{
  /// <summary>The part after <c>!</c> in a bundle document's id.</summary>
  public const string BundleSuffix = "bundle";

  private const char Separator = '!';

  /// <summary>Returns a sheet document's id, <c>bundleId!sheetId</c>.</summary>
  /// <exception cref="ArgumentNullException">An id is null.</exception>
  public static string ForSheet(Identity bundleId, Identity sheetId)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentNullException.ThrowIfNull(sheetId);
    return string.Concat(bundleId.Value.ToString("D"), Separator.ToString(), sheetId.Value.ToString("D"));
  }

  /// <summary>Returns the id of the document named by <paramref name="key"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
  public static string ForSheet(SheetDocumentKey key)
  {
    ArgumentNullException.ThrowIfNull(key);
    return ForSheet(key.BundleId, key.SheetId);
  }

  /// <summary>Returns a bundle document's id, <c>bundleId!bundle</c>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundleId"/> is null.</exception>
  public static string ForBundle(Identity bundleId)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    return string.Concat(bundleId.Value.ToString("D"), Separator.ToString(), BundleSuffix);
  }
}