using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>Reads and writes sheets; a sheet's page text and barcodes come from the page it shows.</summary>
public sealed class SheetRepository : ISheetRepository
{
  private readonly ScriniumDbContext _context;

  /// <summary>Creates the repository.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="context"/> is null.</exception>
  public SheetRepository(ScriniumDbContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    _context = context;
  }

  /// <inheritdoc />
  public async Task<Sheet?> GetByIdAsync(Identity id, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);

    Sheet? sheet = await _context.Sheets.SingleOrDefaultAsync(s => s.Id == id, ct);
    if (sheet is null)
    {
      return null;
    }

    // The text and the barcodes belong to the page the sheet shows, not to the sheet.
    Identity sourceFileId = sheet.SourceFileId;
    int sourceIndex = sheet.SourceIndex;
    PageText? text = await _context.PageTexts
      .AsNoTracking()
      .SingleOrDefaultAsync(t => t.SourceFileId == sourceFileId && t.SourceIndex == sourceIndex, ct);
    sheet.SetPageText(text?.Text, text?.Source);
    sheet.SetBarcodes(await _context.PageBarcodes
      .AsNoTracking()
      .Where(b => b.SourceFileId == sourceFileId && b.SourceIndex == sourceIndex)
      .OrderBy(b => b.Ordinal)
      .ToListAsync(ct));
    return sheet;
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<Sheet>> GetByIdsAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(ids);

    if (ids.Count == 0)
    {
      return [];
    }

    List<Identity> idList = ids.Distinct().ToList();
    return await LoadWithTextAsync(_context.Sheets.AsNoTracking().Where(s => idList.Contains(s.Id)), ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<Sheet>> GetByBundleAsync(Identity bundleId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    return await LoadWithTextAsync(_context.Sheets.Where(s => s.BundleId == bundleId).OrderBy(s => s.Position), ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<SheetDocumentKey>> GetKeysInBundlesAsync(IReadOnlyCollection<Identity> bundleIds, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleIds);
    if (bundleIds.Count == 0)
    {
      return [];
    }

    List<Identity> ids = bundleIds.Distinct().ToList();
    return await _context.Sheets
      .Where(s => ids.Contains(s.BundleId))
      .Select(s => new SheetDocumentKey(s.BundleId, s.Id))
      .ToListAsync(ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<SheetDocumentKey>> GetKeysAsync(IReadOnlyCollection<Identity> sheetIds, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheetIds);
    if (sheetIds.Count == 0)
    {
      return [];
    }

    List<Identity> ids = sheetIds.Distinct().ToList();
    return await _context.Sheets
      .Where(s => ids.Contains(s.Id))
      .Select(s => new SheetDocumentKey(s.BundleId, s.Id))
      .ToListAsync(ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<SheetTextSource>> GetTextSourcesInBundleAsync(Identity bundleId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleId);

    // One row per sheet with only the file and the text's source; the texts themselves stay in the database.
    return await _context.Sheets
      .AsNoTracking()
      .Where(s => s.BundleId == bundleId)
      .OrderBy(s => s.Position)
      .Select(s => new SheetTextSource(
        s.SourceFileId,
        _context.PageTexts
          .Where(t => t.SourceFileId == s.SourceFileId && t.SourceIndex == s.SourceIndex)
          .Select(t => (PageTextSource?)t.Source)
          .FirstOrDefault()))
      .ToListAsync(ct);
  }

  /// <inheritdoc />
  public async Task<int> CountInBundleAsync(Identity bundleId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    return await _context.Sheets.CountAsync(s => s.BundleId == bundleId, ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyDictionary<Identity, int>> CountInBundlesAsync(IReadOnlyCollection<Identity> bundleIds, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleIds);
    if (bundleIds.Count == 0)
    {
      return new Dictionary<Identity, int>();
    }

    List<Identity> ids = bundleIds.Distinct().ToList();
    return await _context.Sheets
      .Where(s => ids.Contains(s.BundleId))
      .GroupBy(s => s.BundleId)
      .Select(g => new { BundleId = g.Key, Count = g.Count() })
      .ToDictionaryAsync(r => r.BundleId, r => r.Count, ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<SheetPageNumber>> GetPageNumbersAsync(IReadOnlyCollection<Identity> sheetIds, IReadOnlyCollection<string> callerTokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheetIds);
    ArgumentNullException.ThrowIfNull(callerTokens);

    List<string> tokens = PrincipalTokens.Normalize(callerTokens).ToList();
    if (sheetIds.Count == 0 || tokens.Count == 0)
    {
      return [];
    }

    // One query: each sheet's rank is the number of sheets of its bundle at or before its position
    // (an index range on BundleId, Position), for sheets whose bundle has an ACL row with a caller token.
    List<Identity> idList = sheetIds.Distinct().ToList();
    return await _context.Sheets
      .AsNoTracking()
      .Where(s => idList.Contains(s.Id)
        && _context.Acls.Any(a => a.ResourceId == s.BundleId && tokens.Contains(a.PrincipalToken)))
      .Select(s => new SheetPageNumber(s.Id, s.BundleId, _context.Sheets.Count(o => o.BundleId == s.BundleId && o.Position <= s.Position)))
      .ToListAsync(ct);
  }

  /// <inheritdoc />
  public async Task<SheetPage?> FindVisiblePageAsync(Identity sheetId, IReadOnlyCollection<string> callerTokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheetId);
    ArgumentNullException.ThrowIfNull(callerTokens);

    List<string> tokens = PrincipalTokens.Normalize(callerTokens).ToList();
    if (tokens.Count == 0)
    {
      return null;
    }

    // Every thumbnail runs this, so access and the page come from one query, and nothing else is read.
    return await _context.Sheets
      .AsNoTracking()
      .Where(s => s.Id == sheetId
        && _context.Acls.Any(a => a.ResourceId == s.BundleId && tokens.Contains(a.PrincipalToken)))
      .Select(s => new SheetPage(s.BundleId, s.SourceFileId, s.SourceIndex))
      .SingleOrDefaultAsync(ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<Identity>> GetIdsInBundleAsync(Identity bundleId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    return await _context.Sheets
      .Where(s => s.BundleId == bundleId)
      .OrderBy(s => s.Position)
      .Select(s => s.Id)
      .ToListAsync(ct);
  }

  /// <inheritdoc />
  public async Task AddAsync(Sheet sheet, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheet);
    await _context.Sheets.AddAsync(sheet, ct);
    await _context.SaveChangesAsync(ct);
  }

  /// <inheritdoc />
  public async Task AddRangeAsync(IReadOnlyCollection<Sheet> sheets, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheets);
    await _context.Sheets.AddRangeAsync(sheets, ct);
    await _context.SaveChangesAsync(ct);
  }

  /// <inheritdoc />
  public async Task UpdateAsync(Sheet sheet, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheet);
    _context.Sheets.Update(sheet);
    await _context.SaveChangesAsync(ct);
  }

  private async Task<IReadOnlyList<Sheet>> LoadWithTextAsync(IQueryable<Sheet> sheets, CancellationToken ct)
  {
    List<SheetWithText> rows = await sheets
      .Select(s => new SheetWithText(
        s,
        _context.PageTexts
          .Where(t => t.SourceFileId == s.SourceFileId && t.SourceIndex == s.SourceIndex)
          .Select(t => t.Text)
          .FirstOrDefault(),
        _context.PageTexts
          .Where(t => t.SourceFileId == s.SourceFileId && t.SourceIndex == s.SourceIndex)
          .Select(t => (PageTextSource?)t.Source)
          .FirstOrDefault()))
      .ToListAsync(ct);

    // A second query: few pages have barcodes, and joining them would repeat the page's text for each.
    List<PageBarcode> barcodes = await _context.PageBarcodes
      .AsNoTracking()
      .Where(b => sheets.Any(s => s.SourceFileId == b.SourceFileId && s.SourceIndex == b.SourceIndex))
      .ToListAsync(ct);
    ILookup<(Identity SourceFileId, int SourceIndex), PageBarcode> barcodesByPage = barcodes
      .OrderBy(b => b.Ordinal)
      .ToLookup(b => (b.SourceFileId, b.SourceIndex));

    foreach (SheetWithText row in rows)
    {
      row.Sheet.SetPageText(row.Text, row.Text is null ? null : row.Source);
      row.Sheet.SetBarcodes(barcodesByPage[(row.Sheet.SourceFileId, row.Sheet.SourceIndex)].ToList());
    }

    return rows.Select(r => r.Sheet).ToList();
  }

  private sealed record SheetWithText(Sheet Sheet, string? Text, PageTextSource? Source);
}