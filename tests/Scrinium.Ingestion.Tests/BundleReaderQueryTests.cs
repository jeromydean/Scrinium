using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services;

namespace Scrinium.Ingestion.Tests;

// STOR-2: how many queries the reads behind every thumbnail and page list cost, with the real repositories.
public sealed class BundleReaderQueryTests : IDisposable
{
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
  private static readonly string[] CallerTokens = ["user_alice", "dept_a"];

  private readonly SqliteTestDatabase _database = new();
  private readonly InMemoryStorage _storage = new();
  private readonly CommandRecorder _recorder = new();
  private readonly ScriniumDbContext _context;
  private readonly BundleReader _reader;
  private long _lastNumber;

  public BundleReaderQueryTests()
  {
    _context = _database.CreateContext(_recorder);
    _reader = new BundleReader(
      new BundleRepository(_context),
      new SheetRepository(_context),
      new SourceFileRepository(_context),
      new RenditionRequestRepository(_context, TimeProvider.System),
      _storage);
  }

  [Fact]
  public async Task OpenRenditionAsync_StoredThumbnail_RunsOneQueryWithoutTextOrBarcodes()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    List<Sheet> sheets = await AddBundleAsync(pages: 2, "dept_a");
    using (MemoryStream image = new([1, 2, 3]))
    {
      await _storage.PutBlobAsync(RenditionKeys.For(sheets[1].SourceFileId, 1, RenditionKind.Thumbnail), image, "image/jpeg", ct);
    }

    RenditionResult result = await _reader.OpenRenditionAsync(sheets[1].Id, RenditionKind.Thumbnail, CallerTokens, ct);

    Assert.IsType<RenditionResult.Found>(result);
    AssertReadsNoPageContent(Assert.Single(_recorder.Commands));
  }

  [Fact]
  public async Task OpenRenditionAsync_SheetTheCallerMayNotSee_RunsOneQueryAndOpensNoBlob()
  {
    List<Sheet> sheets = await AddBundleAsync(pages: 1, "user_bob");

    RenditionResult result = await _reader.OpenRenditionAsync(sheets[0].Id, RenditionKind.Thumbnail, CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<RenditionResult.NotFound>(result);
    Assert.Single(_recorder.Commands);
    Assert.Empty(_storage.Opens);
  }

  [Fact]
  public async Task GetSheetsAsync_OneAndTwentyPages_RunsTheSameNumberOfQueriesWithoutTextOrBarcodes()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    List<Sheet> one = await AddBundleAsync(pages: 1, "dept_a");
    List<Sheet> twenty = await AddBundleAsync(pages: 20, "dept_a");

    BundleSheetsResult small = await _reader.GetSheetsAsync(one[0].BundleId, CallerTokens, ct);
    int smallCount = _recorder.Commands.Count;
    BundleSheetsResult large = await _reader.GetSheetsAsync(twenty[0].BundleId, CallerTokens, ct);

    Assert.Equal(one.Select(s => s.Id), Assert.IsType<BundleSheetsResult.Found>(small).Bundle.SheetIds);
    Assert.Equal(twenty.Select(s => s.Id), Assert.IsType<BundleSheetsResult.Found>(large).Bundle.SheetIds);
    Assert.NotEqual(0, smallCount);
    Assert.Equal(smallCount, _recorder.Commands.Count - smallCount);
    Assert.All(_recorder.Commands, AssertReadsNoPageContent);
  }

  public void Dispose()
  {
    _context.Dispose();
    _database.Dispose();
  }

  private static void AssertReadsNoPageContent(string command)
  {
    Assert.DoesNotContain("PageTexts", command, StringComparison.Ordinal);
    Assert.DoesNotContain("PageBarcodes", command, StringComparison.Ordinal);
  }

  // Added through the database's own context, so the recorder sees only the reader's commands.
  private async Task<List<Sheet>> AddBundleAsync(int pages, string token)
  {
    ScriniumDbContext context = _database.Context;
    string contentHash = Guid.NewGuid().ToString("N").PadRight(SourceFile.ContentHashLength, '0');
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-" + contentHash, "Synthetic.pdf", ContentTypes.Pdf, 100, contentHash, pages);
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, UploadedAt, TestPrincipals.Alice);
    List<Sheet> sheets = Enumerable.Range(0, pages)
      .Select(i => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, (i + 1) * 1024, file.Id, i, UploadedAt, TestPrincipals.Alice))
      .ToList();
    context.SourceFiles.Add(file);
    context.Bundles.Add(bundle);
    context.Sheets.AddRange(sheets);
    context.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle.Id, token, AccessLevel.Read, AclSource.Person, UploadedAt, null));
    context.PageTexts.AddRange(sheets.Select(s => PageText.Create(file.Id, s.SourceIndex, "Synthetic page", PageTextSource.TextLayer)));
    context.PageBarcodes.Add(PageBarcode.Create(file.Id, 0, 0, BarcodeType.Code128, "INV-1", new BarcodeCorners(new(0.1, 0.1), new(0.3, 0.1), new(0.3, 0.2), new(0.1, 0.2))));
    await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    return sheets;
  }
}