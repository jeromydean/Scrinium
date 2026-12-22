using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Services;

/// <summary>
/// Reads bundles and renditions, deciding access from the bundle's ACL. A missing rendition of a page
/// of a ready file is asked for (<see cref="IRenditionRequestRepository"/>, RENDER-1), and the caller
/// is told it is being rendered; the API itself never renders.
/// </summary>
public sealed class BundleReader : IBundleReader
{
  private readonly IBundleRepository _bundles;
  private readonly ISheetRepository _sheets;
  private readonly ISourceFileRepository _sourceFiles;
  private readonly IRenditionRequestRepository _renditionRequests;
  private readonly IStorageService _storage;

  /// <summary>Creates the reader.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public BundleReader(
    IBundleRepository bundles,
    ISheetRepository sheets,
    ISourceFileRepository sourceFiles,
    IRenditionRequestRepository renditionRequests,
    IStorageService storage)
  {
    ArgumentNullException.ThrowIfNull(bundles);
    ArgumentNullException.ThrowIfNull(sheets);
    ArgumentNullException.ThrowIfNull(sourceFiles);
    ArgumentNullException.ThrowIfNull(renditionRequests);
    ArgumentNullException.ThrowIfNull(storage);
    _bundles = bundles;
    _sheets = sheets;
    _sourceFiles = sourceFiles;
    _renditionRequests = renditionRequests;
    _storage = storage;
  }

  /// <inheritdoc />
  public async Task<BundleSheetsResult> GetSheetsAsync(Identity bundleId, IReadOnlyList<string> callerTokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentNullException.ThrowIfNull(callerTokens);

    Bundle? bundle = await LoadVisibleBundleAsync(bundleId, callerTokens, ct);
    if (bundle is null)
    {
      return new BundleSheetsResult.NotFound();
    }

    IReadOnlyList<Sheet> sheets = await _sheets.GetByBundleAsync(bundle.Id, ct);
    return new BundleSheetsResult.Found(new BundleSheets(bundle.Id, bundle.DocumentNumber, sheets));
  }

  /// <inheritdoc />
  public async Task<RenditionResult> OpenRenditionAsync(Identity sheetId, RenditionKind kind, IReadOnlyList<string> callerTokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheetId);
    ArgumentNullException.ThrowIfNull(callerTokens);

    Sheet? sheet = await _sheets.GetByIdAsync(sheetId, ct);
    if (sheet is null || await LoadVisibleBundleAsync(sheet.BundleId, callerTokens, ct) is null)
    {
      return new RenditionResult.NotFound();
    }

    string blobKey = RenditionKeys.For(sheet.SourceFileId, sheet.SourceIndex, kind);
    StoredBlob? blob = await _storage.OpenBlobAsync(blobKey, ct);
    if (blob is not null)
    {
      return new RenditionResult.Found(blob);
    }

    return await CanRenderAsync(sheet, kind, ct) ? await RequestAsync(sheet, kind, ct) : new RenditionResult.RenditionMissing();
  }

  /// <inheritdoc />
  public async Task<IReadOnlyDictionary<Identity, int>> GetPageNumbersAsync(IReadOnlyCollection<SheetDocumentKey> sheets, IReadOnlyList<string> callerTokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheets);
    ArgumentNullException.ThrowIfNull(callerTokens);

    if (sheets.Count == 0)
    {
      return new Dictionary<Identity, int>();
    }

    IReadOnlyList<SheetPageNumber> numbers = await _sheets.GetPageNumbersAsync(sheets.Select(s => s.SheetId).Distinct().ToList(), callerTokens, ct);
    HashSet<SheetDocumentKey> found = sheets.ToHashSet();
    return numbers
      .Where(n => found.Contains(new SheetDocumentKey(n.BundleId, n.SheetId)))
      .ToDictionary(n => n.SheetId, n => n.PageNumber);
  }

  // A page of a ready file that has not failed to render before.
  private async Task<bool> CanRenderAsync(Sheet sheet, RenditionKind kind, CancellationToken ct)
  {
    SourceFile? file = await _sourceFiles.GetByIdAsync(sheet.SourceFileId, ct);
    return file is { Status: SourceFileStatus.Ready, PageCount: int pageCount }
      && sheet.SourceIndex < pageCount
      && !await _renditionRequests.HasFailedAsync(sheet.SourceFileId, sheet.SourceIndex, kind, ct);
  }

  private async Task<RenditionResult> RequestAsync(Sheet sheet, RenditionKind kind, CancellationToken ct)
  {
    await _renditionRequests.AddIfMissingAsync(sheet.SourceFileId, sheet.SourceIndex, kind, ct);
    return new RenditionResult.Rendering();
  }

  // Returns the bundle when its ACL grants one of the caller's tokens, otherwise null.
  private async Task<Bundle?> LoadVisibleBundleAsync(Identity bundleId, IReadOnlyList<string> callerTokens, CancellationToken ct)
  {
    Bundle? bundle = await _bundles.GetByIdAsync(bundleId, ct);
    return bundle is null || !AccessTokens.Grants(bundle.AllowedAccessTokens, callerTokens) ? null : bundle;
  }
}