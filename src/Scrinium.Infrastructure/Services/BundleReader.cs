using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Services;

/// <summary>Reads bundles and renditions, deciding access from the root sheet's ACL.</summary>
public sealed class BundleReader : IBundleReader
{
  private readonly ISheetRepository _sheets;
  private readonly IStorageService _storage;

  /// <summary>Creates the reader.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public BundleReader(ISheetRepository sheets, IStorageService storage)
  {
    ArgumentNullException.ThrowIfNull(sheets);
    ArgumentNullException.ThrowIfNull(storage);
    _sheets = sheets;
    _storage = storage;
  }

  /// <inheritdoc />
  public async Task<BundleSheetsResult> GetSheetsAsync(Identity bundleId, IReadOnlyList<string> callerTokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentNullException.ThrowIfNull(callerTokens);

    Sheet? sheet = await _sheets.GetByIdAsync(bundleId, ct);
    if (sheet is null)
    {
      return new BundleSheetsResult.NotFound();
    }

    Sheet? root = await LoadVisibleRootAsync(sheet, callerTokens, ct);
    if (root is null)
    {
      return new BundleSheetsResult.NotFound();
    }

    if (sheet.IsChild)
    {
      // Only a caller who may see the bundle learns that the id is a child's.
      return new BundleSheetsResult.NotABundle();
    }

    IReadOnlyList<Sheet> children = await _sheets.GetChildrenAsync(root.Id, ct);
    List<Sheet> ordered = [root, .. children];

    // A root always has a number (Sheet.CreateRoot and Promote require one; the migration numbered older roots).
    return new BundleSheetsResult.Found(new BundleSheets(root.Id, root.DocumentNumber ?? 0, ordered));
  }

  /// <inheritdoc />
  public async Task<RenditionResult> OpenRenditionAsync(Identity sheetId, RenditionKind kind, IReadOnlyList<string> callerTokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheetId);
    ArgumentNullException.ThrowIfNull(callerTokens);

    Sheet? sheet = await _sheets.GetByIdAsync(sheetId, ct);
    if (sheet is null || await LoadVisibleRootAsync(sheet, callerTokens, ct) is null)
    {
      return new RenditionResult.NotFound();
    }

    string blobKey = RenditionKeys.For(sheet.SourceFileId, sheet.SourceIndex, kind);
    StoredBlob? blob = await _storage.OpenBlobAsync(blobKey, ct);
    return blob is null ? new RenditionResult.RenditionMissing() : new RenditionResult.Found(blob);
  }

  // Returns the sheet's root when its ACL grants one of the caller's tokens, otherwise null.
  private async Task<Sheet?> LoadVisibleRootAsync(Sheet sheet, IReadOnlyList<string> callerTokens, CancellationToken ct)
  {
    Sheet? root = sheet.IsRoot ? sheet : await _sheets.GetByIdAsync(sheet.RootId, ct);
    if (root is null || !AccessTokens.Grants(root.AllowedAccessTokens, callerTokens))
    {
      return null;
    }

    return root;
  }
}