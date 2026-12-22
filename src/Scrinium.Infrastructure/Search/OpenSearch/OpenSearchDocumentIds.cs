using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// Sheet document ids, <c>bundleId!sheetId</c>. Documents are routed by bundle, and an id is unique only
/// within a shard, so the bundle id is part of it: a sheet that moves gets a new document under its new
/// bundle, and the old one is deleted by its own id and routing.
/// </summary>
public static class OpenSearchDocumentIds
{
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
}