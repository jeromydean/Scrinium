using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Containers.Tests;

// Short PostgreSQL versions of the SQLite repository tests, to catch Npgsql translation differences
// (Contains over converted ids, correlated subqueries, grouping).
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
  public async Task SheetRepositoryGetByIdsAsync_RootsAndChildren_ReturnsEachWithItsTokensAndPageText()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    Bundle bundle = await AddBundleAsync(database, pages: 2, ["user_test-a", "role_test"], ct);
    Bundle other = await AddBundleAsync(database, pages: 1, ["user_test-b"], ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      SheetRepository repository = new(context, new AclRepository(context, new UuidV7IdGenerator(_time)));

      IReadOnlyList<Sheet> loaded = await repository.GetByIdsAsync(
        [bundle.Sheets[0].Id, bundle.Sheets[1].Id, other.Sheets[0].Id, bundle.Sheets[0].Id, Identity.FromGuid(Guid.NewGuid())],
        ct);

      Dictionary<Identity, Sheet> byId = loaded.ToDictionary(s => s.Id);
      Assert.Equal(3, byId.Count);
      Assert.Equal(["role_test", "user_test-a"], byId[bundle.Sheets[0].Id].AllowedAccessTokens.Order());
      Assert.Equal(["user_test-b"], byId[other.Sheets[0].Id].AllowedAccessTokens);
      Assert.Empty(byId[bundle.Sheets[1].Id].AllowedAccessTokens);
      Assert.Equal(bundle.Sheets[0].Id, byId[bundle.Sheets[1].Id].ParentSheetId);
      Assert.Equal("Synthetic page 0", byId[bundle.Sheets[0].Id].PageText);
      Assert.Equal("Synthetic page 1", byId[bundle.Sheets[1].Id].PageText);
    }
  }

  [ContainerFact]
  public async Task SourceFileRepositoryGetByIdsAsync_KnownUnknownAndRepeatedIds_ReturnsEachKnownFileOnce()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    Bundle first = await AddBundleAsync(database, pages: 1, ["user_test-a"], ct);
    Bundle second = await AddBundleAsync(database, pages: 1, ["user_test-a"], ct);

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
    Bundle first = await AddBundleAsync(database, pages: 1, ["user_test-a"], ct);
    Bundle second = await AddBundleAsync(database, pages: 1, ["user_test-a"], ct);
    Bundle without = await AddBundleAsync(database, pages: 1, ["user_test-a"], ct);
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
  public async Task OutboxRepositoryAddSheetIndexMessagesForAllSheetsAsync_SheetsAcrossBatches_QueuesOneMessageWithADeliveryPerSheet()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await DatabaseAsync(ct);
    Bundle bundle = await AddBundleAsync(database, pages: 5, ["user_test-a"], ct);

    int queued;
    int sheetCount;
    await using (ScriniumDbContext context = database.CreateContext())
    {
      sheetCount = await context.Sheets.CountAsync(ct);
      queued = await new OutboxRepository(context, new UuidV7IdGenerator(_time), _time).AddSheetIndexMessagesForAllSheetsAsync(2, ct);
    }

    // The class's other tests add sheets to the same database; every sheet is queued.
    Assert.Equal(sheetCount, queued);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      List<OutboxMessage> messages = await context.OutboxMessages.AsNoTracking().Include(m => m.Deliveries).ToListAsync(ct);
      Dictionary<Identity, OutboxMessage> bySheet = messages.ToDictionary(EntityIdOf);
      Assert.All(bundle.Sheets, sheet =>
      {
        OutboxMessage message = bySheet[sheet.Id];
        Assert.Equal(OutboxMessageTypes.SheetIndexed, message.Type);
        Assert.Equal(Now.UtcDateTime, message.CreatedAt);
        Assert.Equal(OutboxSubscriptions.SearchIndexer, Assert.Single(message.Deliveries).Consumer);
      });
    }
  }

  private Task<PostgresTestDatabase> DatabaseAsync(CancellationToken ct) => _postgres.DatabaseForAsync(GetType(), ct);

  // A source file with a root and children, each page with text, and ACL rows on the root. The
  // document number comes from the real sequence, so bundles of different tests never collide.
  private async Task<Bundle> AddBundleAsync(PostgresTestDatabase database, int pages, string[] tokens, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      long number = await new PostgresDocumentNumberAllocator(context).NextAsync(ct);
      // A distinct content hash per file, as distinct uploads have.
      string contentHash = Guid.NewGuid().ToString("N").PadRight(SourceFile.ContentHashLength, '0');
      SourceFile file = SourceFile.CreateOriginal(
        Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid().ToString("N"), "Synthetic Document " + number + ".pdf", ContentTypes.Pdf, 100, contentHash, pages);
      context.SourceFiles.Add(file);
      Sheet root = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), number, file.Id, 0, Now, "test-uploader");
      List<Sheet> sheets = [root];
      for (int i = 1; i < pages; i++)
      {
        sheets.Add(Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), root, i, file.Id, i, Now, "test-uploader"));
      }

      context.Sheets.AddRange(sheets);
      context.PageTexts.AddRange(Enumerable.Range(0, pages).Select(i => PageText.Create(file.Id, i, "Synthetic page " + i)));
      await context.SaveChangesAsync(ct);
      await new AclRepository(context, new UuidV7IdGenerator(_time)).AddAsync(root.Id, tokens, ct);
      return new Bundle(file, sheets);
    }
  }

  private static Identity EntityIdOf(OutboxMessage message) =>
    OutboxPayload.TryReadEntityId(message.Payload, out Identity? id) && id is not null
      ? id
      : throw new InvalidOperationException("The outbox payload names no entity.");

  private sealed record Bundle(SourceFile File, IReadOnlyList<Sheet> Sheets);
}