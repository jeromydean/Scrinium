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
  public async Task<BundleDetails?> GetDetailsAsync(Identity bundleId, IReadOnlyList<string> callerTokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentNullException.ThrowIfNull(callerTokens);

    Bundle? bundle = await LoadVisibleBundleAsync(bundleId, callerTokens, ct);
    if (bundle is null)
    {
      return null;
    }

    IReadOnlyList<SheetTextSource> sheets = await _sheets.GetTextSourcesInBundleAsync(bundle.Id, ct);
    IReadOnlyList<BundleFile> files = await LoadOriginalsAsync(sheets, ct);
    string? fileTitle = null;
    if (files.Count > 0)
    {
      IReadOnlyDictionary<Identity, IReadOnlyList<SourceFileMetadata>> metadata = await _sourceFiles.GetMetadataForFilesAsync([files[0].SourceFileId], ct);
      fileTitle = metadata.TryGetValue(files[0].SourceFileId, out IReadOnlyList<SourceFileMetadata>? pairs)
        ? pairs.FirstOrDefault(p => p.Key == FileMetadataKeys.Title && !string.IsNullOrWhiteSpace(p.Value))?.Value.Trim()
        : null;
    }

    AccessLevel? callerLevel = AccessDecision.LevelFor(bundle.AccessEntries, callerTokens);
    return new BundleDetails(
      bundle.Id,
      bundle.DocumentNumber,
      fileTitle,
      BundleTitle.Display(bundle.Title, fileTitle, bundle.DocumentNumber, files.Count > 0 ? files[0].FileName : null),
      bundle.CreatedAt,
      bundle.CreatedBy,
      sheets.Count,
      files,
      PageTextCounts.From(sheets),
      AccessSummary.From(bundle.AllowedAccessTokens),
      AccessDecision.Allows(callerLevel, AccessLevel.Manage),
      bundle.Title,
      bundle.DocumentTypeId,
      bundle.TagIds,
      bundle.PropertiesVersion,
      bundle.PropertiesChangedAt,
      bundle.PropertiesChangedBy,
      callerLevel)
    {
      Properties = Core.Metadata.BundleProperties.Of(bundle),
    };
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<BundleFileMetadata>?> GetMetadataAsync(Identity bundleId, IReadOnlyList<string> callerTokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentNullException.ThrowIfNull(callerTokens);

    Bundle? bundle = await LoadVisibleBundleAsync(bundleId, callerTokens, ct);
    if (bundle is null)
    {
      return null;
    }

    IReadOnlyList<BundleFile> files = await LoadOriginalsAsync(await _sheets.GetTextSourcesInBundleAsync(bundle.Id, ct), ct);
    if (files.Count == 0)
    {
      return [];
    }

    IReadOnlyDictionary<Identity, IReadOnlyList<SourceFileMetadata>> metadata =
      await _sourceFiles.GetMetadataForFilesAsync(files.Select(f => f.SourceFileId).ToList(), ct);
    return files
      .Select(f => new BundleFileMetadata(
        f.SourceFileId,
        f.FileName,
        metadata.TryGetValue(f.SourceFileId, out IReadOnlyList<SourceFileMetadata>? pairs)
          ? pairs.OrderBy(p => p.Ordinal).Select(p => new MetadataEntry(p.Key, p.Value)).ToList()
          : []))
      .ToList();
  }

  /// <inheritdoc />
  public async Task<SheetText?> GetSheetTextAsync(Identity sheetId, IReadOnlyList<string> callerTokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheetId);
    ArgumentNullException.ThrowIfNull(callerTokens);

    Sheet? sheet = await _sheets.GetByIdAsync(sheetId, ct);
    if (sheet is null || await LoadVisibleBundleAsync(sheet.BundleId, callerTokens, ct) is null)
    {
      return null;
    }

    return new SheetText(sheet.Id, sheet.PageText, sheet.PageTextSource) { Barcodes = sheet.Barcodes };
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

  // The originals behind the sheets' files, in the order of their first page; a conversion is described by its
  // original, with the conversion's page count when the original has none.
  private async Task<IReadOnlyList<BundleFile>> LoadOriginalsAsync(IReadOnlyList<SheetTextSource> sheets, CancellationToken ct)
  {
    List<Identity> fileIds = sheets.Select(s => s.SourceFileId).Distinct().ToList();
    if (fileIds.Count == 0)
    {
      return [];
    }

    Dictionary<Identity, SourceFile> files = (await _sourceFiles.GetByIdsAsync(fileIds, ct)).ToDictionary(f => f.Id);
    List<Identity> missingOriginals = files.Values
      .Select(f => f.ConvertedFromId)
      .OfType<Identity>()
      .Where(id => !files.ContainsKey(id))
      .Distinct()
      .ToList();
    if (missingOriginals.Count > 0)
    {
      foreach (SourceFile original in await _sourceFiles.GetByIdsAsync(missingOriginals, ct))
      {
        files[original.Id] = original;
      }
    }

    List<BundleFile> result = [];
    HashSet<Identity> seen = [];
    foreach (Identity fileId in fileIds)
    {
      if (!files.TryGetValue(fileId, out SourceFile? file))
      {
        continue;
      }

      SourceFile original = file.ConvertedFromId is Identity originalId && files.TryGetValue(originalId, out SourceFile? found) ? found : file;
      if (seen.Add(original.Id))
      {
        result.Add(new BundleFile(original.Id, original.FileName, original.ContentType, original.SizeBytes, original.PageCount ?? file.PageCount));
      }
    }

    return result;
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
    return bundle is null || !PrincipalTokens.Grants(bundle.AllowedAccessTokens, callerTokens) ? null : bundle;
  }
}