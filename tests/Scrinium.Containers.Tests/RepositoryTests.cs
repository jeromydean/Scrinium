using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services;

namespace Scrinium.Containers.Tests;

// Short PostgreSQL versions of the SQLite repository tests, to catch Npgsql translation differences
// (Contains over converted ids, correlated subqueries, grouping), and the row locks that only PostgreSQL takes.
public sealed class RepositoryTests
{
  private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

  private readonly PostgresFixture _postgres;
  private readonly FakeTimeProvider _time = new(Now);

  public RepositoryTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task SheetRepositoryGetByIdsAsync_SheetsOfTwoBundles_ReturnsEachOnceWithItsBundleAndPageText()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    Seeded seeded = await AddBundleAsync(database, pages: 2, ["user_test-a", "role_test"], ct);
    Seeded other = await AddBundleAsync(database, pages: 1, ["user_test-b"], ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      IReadOnlyList<Sheet> loaded = await new SheetRepository(context).GetByIdsAsync(
        [seeded.Sheets[0].Id, seeded.Sheets[1].Id, other.Sheets[0].Id, seeded.Sheets[0].Id, Identity.FromGuid(Guid.NewGuid())],
        ct);

      Dictionary<Identity, Sheet> byId = loaded.ToDictionary(s => s.Id);
      Assert.Equal(3, byId.Count);
      Assert.Equal(seeded.Bundle.Id, byId[seeded.Sheets[1].Id].BundleId);
      Assert.Equal(other.Bundle.Id, byId[other.Sheets[0].Id].BundleId);
      Assert.Equal("Synthetic page 0", byId[seeded.Sheets[0].Id].PageText);
      Assert.Equal("Synthetic page 1", byId[seeded.Sheets[1].Id].PageText);
    }
  }

  [ContainerFact]
  public async Task SourceFileRepositoryUpsertPageTextsAsync_OcrText_ReplacesThePageAndSheetsLoadItsSource()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    Seeded seeded = await AddBundleAsync(database, pages: 2, ["user_test-a"], ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      await new SourceFileRepository(context).UpsertPageTextsAsync(
        seeded.File.Id, [PageText.Create(seeded.File.Id, 1, "Scanned words", PageTextSource.Ocr)], ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      IReadOnlyList<PageText> texts = await new SourceFileRepository(context).GetPageTextsAsync(seeded.File.Id, ct);
      Assert.Equal(
        [(0, "Synthetic page 0", PageTextSource.TextLayer), (1, "Scanned words", PageTextSource.Ocr)],
        texts.Select(t => (t.SourceIndex, t.Text, t.Source)));

      IReadOnlyList<Sheet> sheets = await new SheetRepository(context).GetByBundleAsync(seeded.Bundle.Id, ct);
      Assert.Equal([PageTextSource.TextLayer, PageTextSource.Ocr], sheets.Select(s => s.PageTextSource));
      Sheet? second = await new SheetRepository(context).GetByIdAsync(seeded.Sheets[1].Id, ct);
      Assert.Equal(("Scanned words", (PageTextSource?)PageTextSource.Ocr), (second?.PageText, second?.PageTextSource));
    }
  }

  [ContainerFact]
  public async Task SheetRepositoryGetTextSourcesInBundleAsync_TextLayerOcrAndMissingText_ReturnsEachSheetsSourceInPositionOrder()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    Seeded seeded = await AddBundleAsync(database, pages: 3, ["user_test-a"], ct);
    await AddBundleAsync(database, pages: 1, ["user_test-a"], ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      await new SourceFileRepository(context).ReplacePageTextsAsync(
        seeded.File.Id,
        [PageText.Create(seeded.File.Id, 0, "Typed", PageTextSource.TextLayer), PageText.Create(seeded.File.Id, 1, "Scanned", PageTextSource.Ocr)],
        ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      IReadOnlyList<SheetTextSource> sources = await new SheetRepository(context).GetTextSourcesInBundleAsync(seeded.Bundle.Id, ct);

      Assert.Equal(
        [new SheetTextSource(seeded.File.Id, PageTextSource.TextLayer), new SheetTextSource(seeded.File.Id, PageTextSource.Ocr), new SheetTextSource(seeded.File.Id, null)],
        sources);
    }
  }

  [ContainerFact]
  public async Task SheetRepositoryCountInBundlesAsync_ThreeBundlesOneUnknown_CountsEachKnownBundleInOneGroupedQuery()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    Seeded three = await AddBundleAsync(database, pages: 3, ["user_test-a"], ct);
    Seeded one = await AddBundleAsync(database, pages: 1, ["user_test-a"], ct);
    Seeded notAsked = await AddBundleAsync(database, pages: 2, ["user_test-a"], ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      IReadOnlyDictionary<Identity, int> counts = await new SheetRepository(context).CountInBundlesAsync(
        [three.Bundle.Id, one.Bundle.Id, three.Bundle.Id, Identity.FromGuid(Guid.NewGuid())],
        ct);

      Assert.Equal(2, counts.Count);
      Assert.Equal(3, counts[three.Bundle.Id]);
      Assert.Equal(1, counts[one.Bundle.Id]);
      Assert.False(counts.ContainsKey(notAsked.Bundle.Id));
    }
  }

  [ContainerFact]
  public async Task SheetRepositoryGetPageNumbersAsync_SparsePositionsMovedSheetAndTokens_RanksVisibleSheetsInTheirCurrentBundle()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    string[] tokens = ["user_test-a"];
    Seeded seeded = await AddBundleAsync(database, pages: 3, tokens, ct);
    Seeded other = await AddBundleAsync(database, pages: 2, tokens, ct);
    Seeded hidden = await AddBundleAsync(database, pages: 1, ["user_test-b"], ct);
    // Moved to the end of the other bundle: its page 3 there, and the seeded bundle has 2 pages left.
    await MoveAsync(database, seeded.Sheets[0].Id, other.Bundle.Id, tokens, ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      IReadOnlyList<SheetPageNumber> pages = await new SheetRepository(context).GetPageNumbersAsync(
        [seeded.Sheets[2].Id, seeded.Sheets[0].Id, other.Sheets[1].Id, hidden.Sheets[0].Id, Identity.FromGuid(Guid.NewGuid())],
        ["user_test-a", "role_unused"],
        ct);

      Dictionary<Identity, SheetPageNumber> byId = pages.ToDictionary(p => p.SheetId);
      Assert.Equal(3, byId.Count);
      Assert.Equal((seeded.Bundle.Id, 2), (byId[seeded.Sheets[2].Id].BundleId, byId[seeded.Sheets[2].Id].PageNumber));
      Assert.Equal((other.Bundle.Id, 3), (byId[seeded.Sheets[0].Id].BundleId, byId[seeded.Sheets[0].Id].PageNumber));
      Assert.Equal((other.Bundle.Id, 2), (byId[other.Sheets[1].Id].BundleId, byId[other.Sheets[1].Id].PageNumber));
    }
  }

  [ContainerFact]
  public async Task SheetRepositoryFindVisiblePageAsync_VisibleHiddenAndUnknownSheet_FindsOnlyTheVisiblePage()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    Seeded visible = await AddBundleAsync(database, pages: 2, ["user_test-a", "role_test"], ct);
    Seeded hidden = await AddBundleAsync(database, pages: 1, ["user_test-b"], ct);
    string[] tokens = ["user_test-a", "role_test"];

    await using (ScriniumDbContext context = database.CreateContext())
    {
      SheetRepository repository = new(context);

      Assert.Equal(new SheetPage(visible.Bundle.Id, visible.File.Id, 1), await repository.FindVisiblePageAsync(visible.Sheets[1].Id, tokens, ct));
      Assert.Null(await repository.FindVisiblePageAsync(hidden.Sheets[0].Id, tokens, ct));
      Assert.Null(await repository.FindVisiblePageAsync(Identity.FromGuid(Guid.NewGuid()), tokens, ct));
    }
  }

  [ContainerFact]
  public async Task SheetRepositoryGetIdsInBundleAsync_SheetMovedIn_ReturnsPositionOrder()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    string[] tokens = ["user_test-a"];
    Seeded source = await AddBundleAsync(database, pages: 3, tokens, ct);
    Seeded target = await AddBundleAsync(database, pages: 2, tokens, ct);
    await MoveAsync(database, source.Sheets[0].Id, target.Bundle.Id, tokens, ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      SheetRepository repository = new(context);

      Assert.Equal([source.Sheets[1].Id, source.Sheets[2].Id], await repository.GetIdsInBundleAsync(source.Bundle.Id, ct));
      Assert.Equal([target.Sheets[0].Id, target.Sheets[1].Id, source.Sheets[0].Id], await repository.GetIdsInBundleAsync(target.Bundle.Id, ct));
    }
  }

  [ContainerFact]
  public async Task BundleRepositoryGetByIdsAsync_KnownUnknownAndRepeatedIds_ReturnsEachKnownBundleOnceWithItsTokens()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    Seeded first = await AddBundleAsync(database, pages: 1, ["user_test-a", "role_test"], ct);
    Seeded second = await AddBundleAsync(database, pages: 1, ["user_test-b"], ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      IReadOnlyList<Bundle> loaded = await new BundleRepository(context).GetByIdsAsync(
        [first.Bundle.Id, second.Bundle.Id, first.Bundle.Id, Identity.FromGuid(Guid.NewGuid())],
        ct);

      Dictionary<Identity, Bundle> byId = loaded.ToDictionary(b => b.Id);
      Assert.Equal(2, byId.Count);
      Assert.Equal(["role_test", "user_test-a"], byId[first.Bundle.Id].AllowedAccessTokens.Order());
      Assert.Equal(["user_test-b"], byId[second.Bundle.Id].AllowedAccessTokens);
      Assert.Equal(first.Bundle.DocumentNumber, byId[first.Bundle.Id].DocumentNumber);
    }
  }

  [ContainerFact]
  public async Task BundleRepositoryLockAsync_BundleLockedByAnotherTransaction_WaitsUntilItEnds()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    Seeded seeded = await AddBundleAsync(database, pages: 1, ["user_test-a"], ct);

    await using (ScriniumDbContext holder = database.CreateContext())
    await using (ScriniumDbContext waiter = database.CreateContext())
    {
      await using (IDbContextTransaction held = await holder.Database.BeginTransactionAsync(ct))
      await using (IDbContextTransaction waiting = await waiter.Database.BeginTransactionAsync(ct))
      {
        await new BundleRepository(holder).LockAsync(seeded.Bundle.Id, ct);

        Task second = new BundleRepository(waiter).LockAsync(seeded.Bundle.Id, ct);
        Task first = await Task.WhenAny(second, Task.Delay(TimeSpan.FromMilliseconds(500), ct));
        Assert.NotSame(second, first);

        await held.CommitAsync(ct);
        await second.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await waiting.CommitAsync(ct);
      }
    }
  }

  [ContainerFact]
  public async Task BundleRepositoryLockAsync_UnknownBundle_ThrowsKeyNotFoundException()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);

    await using (ScriniumDbContext context = database.CreateContext())
    await using (IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(ct))
    {
      await Assert.ThrowsAsync<KeyNotFoundException>(() => new BundleRepository(context).LockAsync(Identity.FromGuid(Guid.NewGuid()), ct));
    }
  }

  [ContainerFact]
  public async Task SheetHierarchyServiceMoveToBundleAsync_OppositeMovesAtOnce_BothSucceedWithoutADeadlock()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    string[] tokens = ["user_test-a"];
    Seeded left = await AddBundleAsync(database, pages: 2, tokens, ct);
    Seeded right = await AddBundleAsync(database, pages: 2, tokens, ct);

    // Both moves lock the same two bundles; the ascending-id lock order keeps them from deadlocking.
    await Task.WhenAll(
      MoveAsync(database, left.Sheets[0].Id, right.Bundle.Id, tokens, ct),
      MoveAsync(database, right.Sheets[0].Id, left.Bundle.Id, tokens, ct)).WaitAsync(TimeSpan.FromSeconds(30), ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      List<Sheet> leftSheets = await context.Sheets.AsNoTracking().Where(s => s.BundleId == left.Bundle.Id).ToListAsync(ct);
      List<Sheet> rightSheets = await context.Sheets.AsNoTracking().Where(s => s.BundleId == right.Bundle.Id).ToListAsync(ct);
      Assert.Equal(new[] { left.Sheets[1].Id.Value, right.Sheets[0].Id.Value }.Order(), leftSheets.Select(s => s.Id.Value).Order());
      Assert.Equal(new[] { right.Sheets[1].Id.Value, left.Sheets[0].Id.Value }.Order(), rightSheets.Select(s => s.Id.Value).Order());
    }
  }

  [ContainerFact]
  public async Task SourceFileRepositoryGetByIdsAsync_KnownUnknownAndRepeatedIds_ReturnsEachKnownFileOnce()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    Seeded first = await AddBundleAsync(database, pages: 1, ["user_test-a"], ct);
    Seeded second = await AddBundleAsync(database, pages: 1, ["user_test-a"], ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      IReadOnlyList<SourceFile> loaded = await new SourceFileRepository(context).GetByIdsAsync(
        [first.File.Id, second.File.Id, first.File.Id, Identity.FromGuid(Guid.NewGuid())],
        ct);

      Assert.Equal(new[] { first.File.Id, second.File.Id }.OrderBy(id => id.Value), loaded.Select(f => f.Id).OrderBy(id => id.Value));
      Assert.Equal(first.File.FileName, loaded.Single(f => f.Id == first.File.Id).FileName);
    }
  }

  [ContainerFact]
  public async Task SourceFileRepositoryGetMetadataForFilesAsync_TwoFiles_GroupsByFileInOrdinalOrder()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    Seeded first = await AddBundleAsync(database, pages: 1, ["user_test-a"], ct);
    Seeded second = await AddBundleAsync(database, pages: 1, ["user_test-a"], ct);
    Seeded without = await AddBundleAsync(database, pages: 1, ["user_test-a"], ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      SourceFileRepository repository = new(context);
      // Saved out of order, so the order comes from Ordinal.
      await repository.AddMetadataAsync(
        [
          SourceFileMetadata.Create(first.File.Id, 1, "author", "Synthetic Author"),
          SourceFileMetadata.Create(first.File.Id, 0, "title", "Synthetic Document 1"),
          SourceFileMetadata.Create(second.File.Id, 0, "title", "Synthetic Document 2"),
        ],
        ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      IReadOnlyDictionary<Identity, IReadOnlyList<SourceFileMetadata>> byFile = await new SourceFileRepository(context).GetMetadataForFilesAsync(
        [first.File.Id, second.File.Id, without.File.Id],
        ct);

      Assert.Equal(2, byFile.Count);
      Assert.Equal(["title", "author"], byFile[first.File.Id].Select(m => m.Key));
      Assert.Equal("Synthetic Document 2", Assert.Single(byFile[second.File.Id]).Value);
      Assert.False(byFile.ContainsKey(without.File.Id));
    }
  }

  [ContainerFact]
  public async Task SourceFileRepositoryAddAsync_SecondConversionOfTheSameOriginal_IsRefusedByTheUniqueIndex()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    string hash = Guid.NewGuid().ToString("N").PadRight(SourceFile.ContentHashLength, '0');
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid().ToString("N"), "Synthetic.docx", ContentTypes.Docx, 100, hash);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-" + Guid.NewGuid().ToString("N"), 200, hash);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      SourceFileRepository repository = new(context);
      await repository.AddAsync(original, ct);
      await repository.AddAsync(conversion, ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      SourceFile second = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-" + Guid.NewGuid().ToString("N"), 200, hash);

      await Assert.ThrowsAsync<DbUpdateException>(() => new SourceFileRepository(context).AddAsync(second, ct));
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Assert.Equal(conversion.Id, (await new SourceFileRepository(context).FindConversionAsync(original.Id, ct))?.Id);
    }
  }

  private Task<PostgresTestDatabase> DatabaseAsync(CancellationToken ct) => _postgres.DatabaseForAsync(GetType(), ct);

  // A bundle with ACL rows and a source file whose pages are its sheets, each page with text. The
  // document number comes from the real sequence, so bundles of different tests never collide.
  private async Task<Seeded> AddBundleAsync(PostgresTestDatabase database, int pages, string[] tokens, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      long number = await new PostgresDocumentNumberAllocator(context).NextAsync(ct);
      // A distinct content hash per file, as distinct uploads have.
      string contentHash = Guid.NewGuid().ToString("N").PadRight(SourceFile.ContentHashLength, '0');
      SourceFile file = SourceFile.CreateOriginal(
        Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid().ToString("N"), "Synthetic Document " + number + ".pdf", ContentTypes.Pdf, 100, contentHash, pages);
      context.SourceFiles.Add(file);
      Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), number, Now, TestPrincipals.Alice);
      context.Bundles.Add(bundle);
      List<Sheet> sheets = Enumerable.Range(0, pages)
        .Select(i => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, SheetPositions.First + (i * SheetPositions.Step), file.Id, i, Now, TestPrincipals.Alice))
        .ToList();
      context.Sheets.AddRange(sheets);
      context.PageTexts.AddRange(Enumerable.Range(0, pages).Select(i => PageText.Create(file.Id, i, "Synthetic page " + i, PageTextSource.TextLayer)));
      await context.SaveChangesAsync(ct);
      await new AclRepository(context, new UuidV7IdGenerator(_time)).AddAsync(bundle.Id, AccessEntry.ForTokens(tokens, AccessLevel.Manage, AclSource.Person), DateTimeOffset.UnixEpoch, null, ct);
      return new Seeded(bundle, file, sheets);
    }
  }

  private async Task MoveAsync(PostgresTestDatabase database, Identity sheetId, Identity targetBundleId, string[] tokens, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      UuidV7IdGenerator ids = new(_time);
      AclRepository aclRepository = new(context, ids);
      SheetHierarchyService service = new(
        context,
        new BundleRepository(context),
        new SheetRepository(context),
        aclRepository,
        new OutboxRepository(context, ids, _time),
        new IngestionJobRepository(context, _time),
        new StatusRepository(context, ids, TestActors.PersonOrigin, _time),
        new PostgresDocumentNumberAllocator(context),
        ids,
        TestActors.PersonOrigin,
        _time);
      await service.MoveToBundleAsync(sheetId, targetBundleId, tokens, ct);
    }
  }

  private static SheetDocumentKey SheetKeyOf(OutboxMessage message) =>
    OutboxPayload.TryReadSheet(message.Payload, out SheetDocumentKey? key) && key is not null
      ? key
      : throw new InvalidOperationException("The outbox payload names no sheet.");

  private static Identity EntityIdOf(OutboxMessage message) =>
    OutboxPayload.TryReadEntityId(message.Payload, out Identity? id) && id is not null
      ? id
      : throw new InvalidOperationException("The outbox payload names no entity.");

  private sealed record Seeded(Bundle Bundle, SourceFile File, IReadOnlyList<Sheet> Sheets);
}