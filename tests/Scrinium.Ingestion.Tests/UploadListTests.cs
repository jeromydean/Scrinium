using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Uploads;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// API-2: IngestionJobRepository's upload list on SQLite. Its PostgreSQL translation is covered by
// UploadListQueryTests in tests/Scrinium.Containers.Tests.
public sealed class UploadListTests : IDisposable
{
  private static readonly string[] AliceTokens = ["user_alice"];
  private static readonly string[] BobTokens = ["user_bob"];
  private static readonly string[] SharedTokens = ["user_alice", "dept_records"];
  private static readonly string[] BobInRecords = ["user_bob", "dept_records"];

  private readonly IngestionHarness _harness = new();

  private IngestionJobRepository Jobs => _harness.Jobs;

  [Fact]
  public async Task ListAsync_UploadsOfOthers_ShowsOnlyThoseWhoseBundleTheCallerMaySee()
  {
    IngestionAccepted alice = await UploadAsync("alice.pdf", AliceTokens, "alice");
    IngestionAccepted shared = await UploadAsync("shared.pdf", SharedTokens, "alice");
    IngestionAccepted bob = await UploadAsync("bob.pdf", BobTokens, "bob");

    UploadListPage page = await ListAsync(BobInRecords, "bob");

    Assert.Equal([bob.JobId, shared.JobId], page.Items.Select(e => e.Job.Id));
    Assert.DoesNotContain(page.Items, e => e.Job.Id == alice.JobId);
  }

  [Fact]
  public async Task ListAsync_Entry_CarriesTheFileAndBundleFacts()
  {
    IngestionAccepted accepted = await UploadAsync("Invoice.pdf", AliceTokens, "alice");
    await _harness.ProcessAllAsync();

    UploadListEntry entry = Assert.Single((await ListAsync(AliceTokens, "alice")).Items);

    Assert.Equal(("Invoice.pdf", ContentTypes.Pdf, (int?)FakeDocumentSplitter.PageCount, (long?)accepted.DocumentNumber), (entry.FileName, entry.ContentType, entry.PageCount, entry.DocumentNumber));
    Assert.True(entry.SizeBytes > 0);
  }

  [Fact]
  public async Task ListAsync_BundleGone_ShowsTheJobToItsUploaderOnly()
  {
    IngestionAccepted accepted = await UploadAsync("gone.pdf", SharedTokens, "alice");
    Bundle bundle = await _harness.Db.Bundles.SingleAsync(TestContext.Current.CancellationToken);
    await new BundleRepository(_harness.Db).DeleteAsync(bundle, TestContext.Current.CancellationToken);

    UploadListEntry entry = Assert.Single((await ListAsync(AliceTokens, "alice")).Items);
    Assert.Equal((accepted.JobId, (long?)null), (entry.Job.Id, entry.DocumentNumber));
    Assert.Empty((await ListAsync(BobInRecords, "bob")).Items);
  }

  [Theory]
  [InlineData(UploadListFilter.All, 3)]
  [InlineData(UploadListFilter.InProgress, 1)]
  [InlineData(UploadListFilter.Failed, 1)]
  [InlineData(UploadListFilter.Mine, 2)]
  public async Task ListAsync_Filter_ShowsItsUploads(UploadListFilter filter, int expected)
  {
    await SeedDoneFailedAndRunningAsync();

    UploadListPage page = await Jobs.ListAsync(new UploadListQuery(BobInRecords, "bob", filter, null, 50), TestContext.Current.CancellationToken);

    Assert.Equal(expected, page.Items.Count);
  }

  [Fact]
  public async Task CountAsync_Uploads_CountsEachFilter()
  {
    await SeedDoneFailedAndRunningAsync();

    UploadCounts counts = await Jobs.CountAsync(BobInRecords, "bob", TestContext.Current.CancellationToken);

    Assert.Equal(new UploadCounts(3, 1, 1, 2), counts);
  }

  [Fact]
  public async Task ListAsync_MineWithoutSubject_IsEmpty()
  {
    await UploadAsync("a.pdf", AliceTokens, "alice");

    UploadListPage page = await Jobs.ListAsync(new UploadListQuery(AliceTokens, null, UploadListFilter.Mine, null, 50), TestContext.Current.CancellationToken);

    Assert.Empty(page.Items);
  }

  [Fact]
  public async Task ListAsync_Pages_ReturnEveryUploadOnceNewestFirstEvenWithEqualTimes()
  {
    // Two pairs share a creation time, so pages split ties.
    List<Identity> uploaded = [];
    for (int i = 0; i < 5; i++)
    {
      if (i % 2 == 1)
      {
        _harness.Time.Advance(TimeSpan.FromSeconds(1));
      }

      uploaded.Add((await UploadAsync("f" + i + ".pdf", AliceTokens, "alice")).JobId);
    }

    List<IngestionJob> seen = [];
    UploadCursor? cursor = null;
    int pages = 0;
    do
    {
      UploadListPage page = await Jobs.ListAsync(new UploadListQuery(AliceTokens, "alice", UploadListFilter.All, cursor, 2), TestContext.Current.CancellationToken);
      seen.AddRange(page.Items.Select(e => e.Job));
      cursor = page.Next;
      pages++;
    }
    while (cursor is not null && pages < 10);

    Assert.Equal(3, pages);
    Assert.Equal(uploaded.Select(id => id.Value).Order(), seen.Select(j => j.Id.Value).Order());
    Assert.Equal(seen.OrderByDescending(j => j.CreatedAt).Select(j => j.CreatedAt), seen.Select(j => j.CreatedAt));
  }

  [Fact]
  public async Task ListAsync_LastPage_HasNoCursor()
  {
    await UploadAsync("a.pdf", AliceTokens, "alice");

    Assert.Null((await Jobs.ListAsync(new UploadListQuery(AliceTokens, "alice", UploadListFilter.All, null, 1), TestContext.Current.CancellationToken)).Next);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(UploadListQuery.MaxLimit + 1)]
  public async Task ListAsync_BadLimit_ThrowsArgumentOutOfRangeException(int limit)
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Jobs.ListAsync(new UploadListQuery(AliceTokens, "alice", UploadListFilter.All, null, limit), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task FindVisibleAsync_VisibleAndHidden_ReturnsOnlyTheVisible()
  {
    IngestionAccepted accepted = await UploadAsync("a.pdf", AliceTokens, "alice");

    Assert.NotNull(await Jobs.FindVisibleAsync(accepted.JobId, AliceTokens, "alice", TestContext.Current.CancellationToken));
    Assert.Null(await Jobs.FindVisibleAsync(accepted.JobId, BobTokens, "bob", TestContext.Current.CancellationToken));
    Assert.Null(await Jobs.FindVisibleAsync(Identity.FromGuid(Guid.NewGuid()), AliceTokens, "alice", TestContext.Current.CancellationToken));
  }

  public void Dispose() => _harness.Dispose();

  // Bob sees: his own finished upload, his own failed one, and alice's running one in a shared bundle.
  private async Task SeedDoneFailedAndRunningAsync()
  {
    await UploadAsync("done.pdf", BobTokens, "bob");
    await _harness.ProcessAllAsync();
    await UploadAsync("Report.docx", BobTokens, "bob", ContentTypes.Docx);
    _harness.Converter.Failures.Enqueue(new IngestionRejectedException("No."));
    await _harness.ProcessAllAsync();
    await UploadAsync("running.pdf", SharedTokens, "alice");
    await UploadAsync("hidden.pdf", AliceTokens, "alice");
  }

  private Task<IngestionAccepted> UploadAsync(string fileName, string[] tokens, string uploader, string contentType = ContentTypes.Pdf) =>
    _harness.UploadAsync(fileName, tokens: tokens, uploadedBy: uploader, contentType: contentType);

  private async Task<UploadListPage> ListAsync(string[] tokens, string subject) =>
    await Jobs.ListAsync(new UploadListQuery(tokens, subject, UploadListFilter.All, null, 50), TestContext.Current.CancellationToken);
}