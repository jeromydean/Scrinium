using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.Uploads;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Containers.Tests;

// API-2 on PostgreSQL: the upload list's query (visibility through ACL rows, filters, counts, the
// conversion's page count, paging across equal times), the guarded reopen of a failed file, the
// event a failure writes with its stage, and the index status query. The SQLite tests in
// Scrinium.Ingestion.Tests cover the rest. Each test uses its own tokens and subjects.
public sealed class UploadListQueryTests
{
  private const string Worker = "host-a/1";
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);
  private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

  private readonly PostgresFixture _postgres;
  private readonly FakeTimeProvider _time = new(Now);

  public UploadListQueryTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task ListAsync_VisibilityFiltersAndCounts_MatchTheRules()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    string team = "dept_" + Guid.NewGuid().ToString("N");
    Identity alice = Identity.FromGuid(Guid.NewGuid());
    Identity bob = Identity.FromGuid(Guid.NewGuid());
    Identity carol = Identity.FromGuid(Guid.NewGuid());
    IngestionJob shared = await AddUploadAsync(database, alice, [team], Now, ct);
    IngestionJob own = await AddUploadAsync(database, bob, [PrincipalTokens.ForUser(bob)], Now.AddSeconds(1), ct);
    IngestionJob aliceOnly = await AddUploadAsync(database, alice, [PrincipalTokens.ForUser(alice)], Now.AddSeconds(2), ct);
    IngestionJob orphan = await AddUploadAsync(database, bob, [], Now.AddSeconds(3), ct, bundle: false);
    await FailAsync(database, own.Id, ct);
    UploadViewer bobViewer = new(bob, [PrincipalTokens.ForUser(bob), team]);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      IngestionJobRepository repository = new(context, _time);
      UploadListPage all = await repository.ListAsync(new UploadListQuery(bobViewer, UploadListFilter.All, null, 50), ct);
      UploadListPage failed = await repository.ListAsync(new UploadListQuery(bobViewer, UploadListFilter.Failed, null, 50), ct);
      UploadCounts counts = await repository.CountAsync(bobViewer, ct);
      UploadListPage everyone = await repository.ListAsync(new UploadListQuery(new UploadViewer(carol, [team], SeesAll: true), UploadListFilter.All, null, 50), ct);

      Assert.Equal([orphan.Id, own.Id, shared.Id], all.Items.Select(e => e.Job.Id));
      Assert.Equal([own.Id], failed.Items.Select(e => e.Job.Id));
      Assert.Equal(new UploadCounts(3, 2, 1, 2), counts);
      Assert.Null(all.Items[0].DocumentNumber);
      Assert.NotNull(all.Items[2].DocumentNumber);
      Assert.Equal((IngestionStage?)IngestionStage.Split, failed.Items[0].Job.FailedStage);
      Assert.Equal([false, true, true], all.Items.Select(e => e.CallerCanRead));

      // With uploads.view-all every upload is listed; only the shared bundle's file name may be shown.
      Assert.Equal(
        [(orphan.Id, false), (aliceOnly.Id, false), (own.Id, false), (shared.Id, true)],
        everyone.Items.Where(e => new[] { orphan.Id, aliceOnly.Id, own.Id, shared.Id }.Contains(e.Job.Id)).Select(e => (e.Job.Id, e.CallerCanRead)));
    }
  }

  [ContainerFact]
  public async Task ListAsync_ConvertedFile_ShowsTheConversionsPageCount()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    Identity subject = Identity.FromGuid(Guid.NewGuid());
    IngestionJob job = await AddUploadAsync(database, subject, [PrincipalTokens.ForUser(subject)], Now, ct, contentType: ContentTypes.Docx);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      SourceFile original = await context.SourceFiles.SingleAsync(f => f.Id == job.SourceFileId, ct);
      context.SourceFiles.Add(SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-" + Guid.NewGuid().ToString("N"), 10, Hash(), 7));
      await context.SaveChangesAsync(ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      UploadListEntry? entry = await new IngestionJobRepository(context, _time).FindVisibleAsync(job.Id, new UploadViewer(subject, [PrincipalTokens.ForUser(subject)]), ct);

      Assert.Equal(((int?)7, ContentTypes.Docx), (entry?.PageCount, entry?.ContentType));
    }
  }

  [ContainerFact]
  public async Task ListAsync_PagesAcrossEqualTimes_ReturnEveryUploadOnce()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    Identity subject = Identity.FromGuid(Guid.NewGuid());
    string[] tokens = [PrincipalTokens.ForUser(subject)];
    List<Guid> added = [];
    foreach (int second in new[] { 0, 0, 1, 1, 1, 2 })
    {
      added.Add((await AddUploadAsync(database, subject, tokens, Now.AddSeconds(second), ct)).Id.Value);
    }

    List<Guid> seen = [];
    await using (ScriniumDbContext context = database.CreateContext())
    {
      IngestionJobRepository repository = new(context, _time);
      UploadCursor? cursor = null;
      do
      {
        UploadListPage page = await repository.ListAsync(new UploadListQuery(new UploadViewer(subject, tokens), UploadListFilter.All, cursor, 2), ct);
        seen.AddRange(page.Items.Select(e => e.Job.Id.Value));
        cursor = page.Next;
      }
      while (cursor is not null && seen.Count < 20);
    }

    Assert.Equal(added.Order(), seen.Order());
    Assert.Equal(added.Count, seen.Distinct().Count());
  }

  [ContainerFact]
  public async Task ReopenIfFailedAsync_TwoCallersAtOnce_OnlyOneReopens()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid().ToString("N"), "a.pdf", ContentTypes.Pdf, 10, Hash());
    file.MarkFailed();
    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.SourceFiles.Add(file);
      await context.SaveChangesAsync(ct);
    }

    bool[] results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(
      async () =>
      {
        await using (ScriniumDbContext context = database.CreateContext())
        {
          return await new SourceFileRepository(context).ReopenIfFailedAsync(file.Id, ct);
        }
      },
      ct)));

    Assert.Single(results, r => r);
  }

  [ContainerFact]
  public async Task IndexStatusService_Backlog_CountsPendingAndDeadAndFindsTheOldest()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    DateTime oldest = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    Identity dead = Identity.FromGuid(Guid.NewGuid());
    await using (ScriniumDbContext context = database.CreateContext())
    {
      await context.OutboxDeliveries.ExecuteDeleteAsync(ct);
      await context.OutboxMessages.ExecuteDeleteAsync(ct);
      context.OutboxMessages.Add(new OutboxMessage(dead, OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(dead), oldest.AddDays(-1), TestActors.System, oldest.AddDays(-1)));
      context.OutboxMessages.Add(new OutboxMessage(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(dead), oldest, TestActors.System, oldest));
      context.OutboxMessages.Add(new OutboxMessage(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(dead), oldest.AddDays(1), TestActors.System, oldest.AddDays(1)));
      await context.SaveChangesAsync(ct);
      await context.OutboxDeliveries.Where(d => d.MessageId == dead).ExecuteUpdateAsync(s => s.SetProperty(d => d.Attempts, OutboxDispatcher.MaxAttempts), ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    using (IndexStatusCache cache = new(_time))
    {
      IndexStatus status = await new IndexStatusService(context, cache).GetAsync(ct);

      Assert.Equal(new IndexStatus(2, 1, oldest), status);
    }
  }

  private static string Hash() => Convert.ToHexStringLower(Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray());

  // An owning job uploaded at createdAt, with its own file and (unless bundle is false) a bundle whose ACL holds tokens.
  private static async Task<IngestionJob> AddUploadAsync(PostgresTestDatabase database, Identity uploader, string[] tokens, DateTimeOffset createdAt, CancellationToken ct, bool bundle = true, string contentType = ContentTypes.Pdf)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid().ToString("N"), "a.file", contentType, 10, Hash());
      context.SourceFiles.Add(file);
      Identity bundleId = Identity.FromGuid(Guid.NewGuid());
      if (bundle)
      {
        long number = await context.Database.SqlQueryRaw<long>("""SELECT nextval('"DocumentNumbers"') AS "Value" """).SingleAsync(ct);
        context.Bundles.Add(Bundle.Create(bundleId, number, createdAt, uploader));
        context.Acls.AddRange(tokens.Select(t => new Acl(Identity.FromGuid(Guid.NewGuid()), bundleId, t, AccessLevel.Manage, AclSource.Person, DateTimeOffset.UnixEpoch, null)));
      }

      IngestionJob job = IngestionJob.Create(Identity.FromGuid(Guid.NewGuid()), file.Id, bundleId, ownsSourceFile: true, contentType, createdAt, uploader);
      context.IngestionJobs.Add(job);
      await context.SaveChangesAsync(ct);
      return job;
    }
  }

  private async Task FailAsync(PostgresTestDatabase database, Identity jobId, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      // Pushed back so other jobs of this database don't block the claim.
      await context.IngestionJobs.Where(j => j.Id != jobId).ExecuteUpdateAsync(s => s.SetProperty(j => j.NotBefore, new DateTime(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc)), ct);
      await context.IngestionJobs.Where(j => j.Id == jobId).ExecuteUpdateAsync(s => s.SetProperty(j => j.NotBefore, Now.UtcDateTime.AddDays(-1)), ct);
      IngestionJobRepository repository = new(context, _time);
      IngestionJob? claimed = await repository.ClaimAsync(Worker, Lease, ct);
      Assert.Equal(jobId, claimed?.Id);
      Assert.True(await repository.FailAsync(jobId, Worker, "IOException: disk", null, ct));
      IngestionJobEvent failed = (await repository.GetEventsAsync(jobId, ct))[^1];
      Assert.Equal((IngestionJobEventKind.Failed, (IngestionStage?)IngestionStage.Split), (failed.Kind, failed.Stage));
    }
  }
}