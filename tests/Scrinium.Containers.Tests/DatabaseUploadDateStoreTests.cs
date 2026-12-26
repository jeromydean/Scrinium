using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.DocumentGenerator.Samples;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Containers.Tests;

// UI-23a: the sample seeder's upload dates on PostgreSQL. Each test has its own bundle and jobs.
public sealed class DatabaseUploadDateStoreTests
{
  private const string Worker = "dates/0";
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
  private static readonly DateTimeOffset Uploaded = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero).AddMicroseconds(123_457);
  private static readonly DateTimeOffset Target = new(2026, 7, 6, 13, 30, 0, TimeSpan.Zero);

  private readonly PostgresFixture _postgres;

  public DatabaseUploadDateStoreTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [ContainerFact]
  public async Task WriteAsync_OneUploadOfABundle_MovesItsSheetsJobAndEventsOnly()
  {
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), Ct);
    (IngestionJob moved, IngestionJob other) = await AddTwoUploadsAsync(database);

    await new DatabaseUploadDateStore(database.ConnectionString).WriteAsync([new UploadDateChange(moved.Id.Value, Target)], Ct);

    TimeSpan move = Target - Uploaded;
    await using (ScriniumDbContext context = database.CreateContext())
    {
      IngestionJob job = await context.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == moved.Id, Ct);
      Assert.Equal(Target, job.UploadedAt);
      Assert.Equal(Target.UtcDateTime, job.CreatedAt);
      Assert.Equal(moved.UpdatedAt + move, job.UpdatedAt);
      List<DateTime> events = await EventsAsync(context, moved);
      Assert.Equal(TimeSpan.FromSeconds(10), events[^1] - events[0]);
      Assert.All(events, at => Assert.InRange(at, Target.UtcDateTime, Target.UtcDateTime.AddSeconds(10)));

      IngestionJob untouched = await context.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == other.Id, Ct);
      Assert.Equal((other.UploadedAt, other.CreatedAt, other.UpdatedAt), (untouched.UploadedAt, untouched.CreatedAt, untouched.UpdatedAt));
      Assert.All(await EventsAsync(context, other), at => Assert.True(at >= other.UploadedAt.UtcDateTime));

      List<DateTimeOffset> sheets = await context.Sheets.Where(s => s.BundleId == moved.BundleId).OrderBy(s => s.Position).Select(s => s.UploadedAt).ToListAsync(Ct);
      Assert.Equal([Target, Target, other.UploadedAt], sheets);
    }
  }

  [ContainerFact]
  public async Task WriteAsync_SameChangeTwiceAndAnUnknownJob_ChangesNothingMore()
  {
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), Ct);
    (IngestionJob moved, _) = await AddTwoUploadsAsync(database);
    DatabaseUploadDateStore store = new(database.ConnectionString);
    UploadDateChange[] changes = [new(moved.Id.Value, Target), new(Guid.NewGuid(), Target)];
    await store.WriteAsync(changes, Ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      List<DateTime> before = await EventsAsync(context, moved);

      await store.WriteAsync(changes, Ct);

      Assert.Equal(before, await EventsAsync(context, moved));
      Assert.Equal(Target, (await context.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == moved.Id, Ct)).UploadedAt);
    }
  }

  private static Task<List<DateTime>> EventsAsync(ScriniumDbContext context, IngestionJob job) =>
    context.IngestionJobEvents.Where(e => e.JobId == job.Id).OrderBy(e => e.At).Select(e => e.At).ToListAsync(Ct);

  // One bundle with two sheets from the first upload and one from a second by the same person, a minute later.
  private static async Task<(IngestionJob First, IngestionJob Second)> AddTwoUploadsAsync(PostgresTestDatabase database)
  {
    FakeTimeProvider time = new(Uploaded);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      Bundle bundle = Bundle.Create(NewId(), Random.Shared.NextInt64(1_000_000, long.MaxValue), time.GetUtcNow(), TestPrincipals.Alice);
      SourceFile file = SourceFile.CreateOriginal(NewId(), "blob-" + Guid.NewGuid().ToString("N"), "a.pdf", ContentTypes.Pdf, 10, Convert.ToHexStringLower([.. Guid.NewGuid().ToByteArray(), .. Guid.NewGuid().ToByteArray()]));
      context.Bundles.Add(bundle);
      context.SourceFiles.Add(file);
      await context.SaveChangesAsync(Ct);
      IngestionJob first = await RunAsync(context, time, bundle, file, [1024, 2048]);
      time.SetUtcNow(Uploaded.AddMinutes(1));
      IngestionJob second = await RunAsync(context, time, bundle, file, [3072]);
      return (first, second);
    }
  }

  private static async Task<IngestionJob> RunAsync(ScriniumDbContext context, FakeTimeProvider time, Bundle bundle, SourceFile file, long[] positions)
  {
    IngestionJobRepository jobs = new(context, time);
    IngestionJob job = IngestionJob.Create(NewId(), file.Id, bundle.Id, true, ContentTypes.Pdf, time.GetUtcNow(), TestPrincipals.Alice);
    await jobs.AddAsync(job, Ct);
    Assert.Equal(job.Id, (await jobs.ClaimAsync(Worker, Lease, Ct))?.Id);
    time.Advance(TimeSpan.FromSeconds(10));
    foreach (IngestionStage stage in new[] { IngestionStage.Split, IngestionStage.Extract, IngestionStage.Barcodes, IngestionStage.Ocr, IngestionStage.Attach })
    {
      Assert.True(await jobs.AdvanceAsync(job.Id, Worker, stage, null, Lease, Ct));
    }

    context.Sheets.AddRange(positions.Select((position, i) => Sheet.Create(NewId(), bundle.Id, position, file.Id, i, job.UploadedAt, job.UploadedBy)));
    await context.SaveChangesAsync(Ct);
    return await context.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == job.Id, Ct);
  }

  private static Identity NewId() => Identity.FromGuid(Guid.NewGuid());
}