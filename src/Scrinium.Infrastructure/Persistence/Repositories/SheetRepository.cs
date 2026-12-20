using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

public sealed class SheetRepository : ISheetRepository
{
  private readonly ScriniumDbContext _context;
  private readonly IAclRepository _aclRepository;

  public SheetRepository(ScriniumDbContext context, IAclRepository aclRepository)
  {
    ArgumentNullException.ThrowIfNull(context);
    ArgumentNullException.ThrowIfNull(aclRepository);
    _context = context;
    _aclRepository = aclRepository;
  }

  public async Task<Sheet?> GetByIdAsync(Identity id, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);

    Sheet? sheet = await _context.Sheets.SingleOrDefaultAsync(s => s.Id == id, ct);
    if (sheet is null)
    {
      return null;
    }

    if (sheet.IsRoot)
    {
      // Only roots have ACL rows; a child's access is decided by its root.
      sheet.SetAllowedAccessTokens(await _aclRepository.GetTokensForResourceAsync(id, ct));
    }

    // The text belongs to the page the sheet shows, not to the sheet.
    Identity sourceFileId = sheet.SourceFileId;
    int sourceIndex = sheet.SourceIndex;
    sheet.SetPageText(await _context.PageTexts
      .Where(t => t.SourceFileId == sourceFileId && t.SourceIndex == sourceIndex)
      .Select(t => t.Text)
      .SingleOrDefaultAsync(ct));
    return sheet;
  }

  public async Task<IReadOnlyList<Sheet>> GetByIdsAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(ids);

    if (ids.Count == 0)
    {
      return [];
    }

    List<Identity> idList = ids.Distinct().ToList();
    List<SheetWithText> rows = await _context.Sheets
      .AsNoTracking()
      .Where(s => idList.Contains(s.Id))
      .Select(s => new SheetWithText(
        s,
        _context.PageTexts
          .Where(t => t.SourceFileId == s.SourceFileId && t.SourceIndex == s.SourceIndex)
          .Select(t => t.Text)
          .FirstOrDefault()))
      .ToListAsync(ct);

    // Only roots have ACL rows; one query for all of them.
    List<Identity> rootIds = rows.Where(r => r.Sheet.IsRoot).Select(r => r.Sheet.Id).ToList();
    Dictionary<Identity, List<string>> tokensByRoot = rootIds.Count == 0
      ? new()
      : (await _context.Acls
          .AsNoTracking()
          .Where(a => rootIds.Contains(a.ResourceId))
          .Select(a => new AclToken(a.ResourceId, a.PrincipalToken))
          .ToListAsync(ct))
        .GroupBy(a => a.ResourceId)
        .ToDictionary(g => g.Key, g => g.Select(a => a.Token).ToList());

    foreach (SheetWithText row in rows)
    {
      row.Sheet.SetPageText(row.Text);
      if (tokensByRoot.TryGetValue(row.Sheet.Id, out List<string>? tokens))
      {
        row.Sheet.SetAllowedAccessTokens(tokens);
      }
    }

    return rows.Select(r => r.Sheet).ToList();
  }

  public async Task<IReadOnlyList<Sheet>> GetChildrenAsync(Identity rootId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(rootId);

    List<SheetWithText> rows = await _context.Sheets
      .Where(s => s.ParentSheetId == rootId)
      .OrderBy(s => s.SequenceNumber)
      .Select(s => new SheetWithText(
        s,
        _context.PageTexts
          .Where(t => t.SourceFileId == s.SourceFileId && t.SourceIndex == s.SourceIndex)
          .Select(t => t.Text)
          .FirstOrDefault()))
      .ToListAsync(ct);

    foreach (SheetWithText row in rows)
    {
      row.Sheet.SetPageText(row.Text);
    }

    return rows.Select(r => r.Sheet).ToList();
  }

  public async Task<bool> HasChildrenAsync(Identity rootId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(rootId);
    return await _context.Sheets.AnyAsync(s => s.ParentSheetId == rootId, ct);
  }

  public async Task<int> GetNextSequenceNumberAsync(Identity rootId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(rootId);

    int? max = await _context.Sheets
      .Where(s => s.ParentSheetId == rootId)
      .MaxAsync(s => (int?)s.SequenceNumber, ct);
    return (max ?? 0) + 1;
  }

  public async Task AddAsync(Sheet sheet, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheet);
    await _context.Sheets.AddAsync(sheet, ct);
    await _context.SaveChangesAsync(ct);
  }

  public async Task UpdateAsync(Sheet sheet, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheet);
    _context.Sheets.Update(sheet);
    await _context.SaveChangesAsync(ct);
  }

  private sealed record SheetWithText(Sheet Sheet, string? Text);

  private sealed record AclToken(Identity ResourceId, string Token);
}