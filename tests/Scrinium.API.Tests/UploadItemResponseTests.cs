using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Uploads;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.API.Tests;

// The jobs are moved through their stages with the real repository on the factory's SQLite database,
// because a job's stage can only change there.
public sealed class UploadItemResponseTests : IClassFixture<ScriniumApiFactory>
{
  private const string Worker = "item-worker";
  private const string Uploader = "uploader";
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);

  private readonly ScriniumApiFactory _factory;

  public UploadItemResponseTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task From_DoneAndNothingPending_IsReadyAndIndexed()
  {
    IngestionJob job = await JobAtAsync(done: true);

    UploadItemResponse item = UploadItemResponse.From(Entry(job, 10423), new IndexStatus(0, 0, null), Uploader);

    Assert.Equal(("ready", (string?)null, true, (string?)null), (item.State, item.Stage, item.Indexed, item.Error));
    Assert.Equal(new UploadStageResponse("Indexed", "done"), item.Stages[^1]);
  }

  [Fact]
  public async Task From_DoneWithOlderChangesPending_IsNotIndexedYet()
  {
    IngestionJob job = await JobAtAsync(done: true);

    UploadItemResponse item = UploadItemResponse.From(Entry(job, 10423), new IndexStatus(4, 0, job.UpdatedAt.AddSeconds(-1)), Uploader);

    Assert.False(item.Indexed);
    Assert.Equal(new UploadStageResponse("Indexed", "active"), item.Stages[^1]);
  }

  [Theory]
  [InlineData(Uploader, true, true)]
  [InlineData("someone-else", true, false)]
  [InlineData(Uploader, false, false)]
  public async Task From_Failed_LetsOnlyTheUploaderRetryWhileTheBundleExists(string caller, bool bundleExists, bool expected)
  {
    IngestionJob job = await JobAtAsync(done: false);

    UploadItemResponse item = UploadItemResponse.From(Entry(job, bundleExists ? 7 : null), new IndexStatus(0, 0, null), caller);

    Assert.Equal(("failed", expected, UploadStatus.GenericError), (item.State, item.CanRetry, item.Error));
  }

  [Fact]
  public async Task From_Progress_IsPassedOn()
  {
    IngestionJob job = await JobAtAsync(done: null, progress: (15, 38));

    UploadItemResponse item = UploadItemResponse.From(Entry(job, 7), new IndexStatus(0, 0, null), null);

    Assert.Equal(new UploadProgressResponse(15, 38), item.Progress);
    Assert.Equal("someone_else", item.UploadedBy);
  }

  [Fact]
  public void From_NullEntry_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => UploadItemResponse.From(null!, new IndexStatus(0, 0, null), null));
  }

  private static UploadListEntry Entry(IngestionJob job, long? documentNumber) =>
    new(job, "a.pdf", ContentTypes.Pdf, 100, 2, documentNumber);

  // done: true finishes the job, false fails it, null leaves it running.
  private async Task<IngestionJob> JobAtAsync(bool? done, (int Done, int Total)? progress = null)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 100, Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"));
      db.SourceFiles.Add(file);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
      IngestionJob job = IngestionJob.Create(Identity.FromGuid(Guid.NewGuid()), file.Id, Identity.FromGuid(Guid.NewGuid()), true, ContentTypes.Pdf, DateTimeOffset.UtcNow, Uploader);
      IngestionJobRepository repository = new(db, TimeProvider.System);
      await repository.AddAsync(job, TestContext.Current.CancellationToken);

      while (await repository.ClaimAsync(Worker, Lease, TestContext.Current.CancellationToken) is IngestionJob claimed)
      {
        if (claimed.Id != job.Id)
        {
          continue;
        }

        if (progress is { } p)
        {
          await repository.ReportProgressAsync(job.Id, Worker, p.Done, p.Total, TestContext.Current.CancellationToken);
        }
        else if (done == true)
        {
          await repository.AdvanceAsync(job.Id, Worker, IngestionStage.Attach, null, Lease, TestContext.Current.CancellationToken);
        }
        else if (done == false)
        {
          await repository.FailAsync(job.Id, Worker, "IOException: disk", null, TestContext.Current.CancellationToken);
        }

        db.ChangeTracker.Clear();
        return await db.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == job.Id, TestContext.Current.CancellationToken);
      }

      throw new InvalidOperationException("The job could not be claimed.");
    }
  }
}