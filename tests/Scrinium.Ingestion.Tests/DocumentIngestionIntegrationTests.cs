using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Moq;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Services;

namespace Scrinium.Ingestion.Tests;

// The upload step only (ARCH-3): it stores the file, the bundle and a job, and makes no sheets. What the
// processing worker does with the job is tested in IngestionPipelineTests.
public sealed class DocumentIngestionIntegrationTests : IDisposable
{
  private static readonly string[] CallerTokens = IngestionHarness.CallerTokens;
  private const string Uploader = IngestionHarness.Uploader;
  private static readonly DateTimeOffset Now = IngestionHarness.Start;

  private readonly IngestionHarness _harness = new();

  private ScriniumDbContext Db => _harness.Db;

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_GetsTheAllocatorsNextNumberTheUploaderAndTheUploadTime()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("test.pdf");

    Bundle bundle = await Db.Bundles.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(accepted.BundleId, bundle.Id);
    Assert.Equal((10423L, Uploader, Now, Now), (bundle.DocumentNumber, bundle.CreatedBy, bundle.CreatedAt, bundle.UpdatedAt));
    Assert.Equal(1, _harness.Numbers.Allocated);
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_ReturnsTheJobTheBundleAndItsNumber()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("test.pdf");

    IngestionJob job = await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(new IngestionAccepted(job.Id, job.BundleId, 10423), accepted);
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_MakesNoSheetsYet()
  {
    await _harness.UploadAsync("test.pdf");

    Assert.Equal(0, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, await Db.PageTexts.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, await Db.SourceFileMetadata.CountAsync(TestContext.Current.CancellationToken));
    Assert.Empty(_harness.Storage.Puts);
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_StoresTheFileOnceAsAPendingSourceFile()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 one file");

    await _harness.UploadAsync("test.pdf", content: content);

    SourceFile file = await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(("test.pdf", ContentTypes.Pdf, (long)content.Length), (file.FileName, file.ContentType, file.SizeBytes));
    Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(content)), file.ContentHash);
    Assert.Equal(SourceFileStatus.Pending, file.Status);
    Assert.Null(file.PageCount);
    Assert.False(file.IsConversion);
    Assert.Equal("blob-1", file.BlobKey);
    Assert.Equal(["blob-1"], _harness.Storage.Keys);
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_QueuesAnOwningJobAtSplitWithTheUploadFacts()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("test.pdf");

    IngestionJob job = await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken);
    SourceFile file = await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((file.Id, accepted.BundleId, true), (job.SourceFileId, job.BundleId, job.OwnsSourceFile));
    Assert.Equal((IngestionStage.Split, 0, Now.UtcDateTime), (job.Stage, job.Attempts, job.NotBefore));
    Assert.Equal((Now, Uploader), (job.UploadedAt, job.UploadedBy));
    Assert.Null(job.LockedBy);
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_TakesEveryIdFromTheGeneratorInCreationOrder()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("test.pdf");

    // Source file, bundle, its ACL row, its index event, then the job.
    Assert.Equal(SequentialIdGenerator.Expected(1), (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id);
    Assert.Equal(SequentialIdGenerator.Expected(2), accepted.BundleId);
    Assert.Equal(SequentialIdGenerator.Expected(3), (await Db.Acls.SingleAsync(TestContext.Current.CancellationToken)).Id);
    Assert.Equal(SequentialIdGenerator.Expected(4), (await Db.OutboxMessages.SingleAsync(TestContext.Current.CancellationToken)).Id);
    Assert.Equal(SequentialIdGenerator.Expected(5), accepted.JobId);
    Assert.Equal(5, _harness.Ids.Count);
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_WritesCallerTokensToTheBundle()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("test.pdf", tokens: ["user_alice", "role_admin", "user_alice"]);

    List<Acl> acls = await Db.Acls.ToListAsync(TestContext.Current.CancellationToken);
    Assert.All(acls, a => Assert.Equal(accepted.BundleId, a.ResourceId));
    Assert.Equal(["role_admin", "user_alice"], acls.Select(a => a.PrincipalToken).Order());
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_WritesOnlyTheBundleEventAtTheUploadTime()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("test.pdf");

    OutboxMessage message = await Db.OutboxMessages.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(OutboxMessageTypes.BundleIndexed, message.Type);
    Assert.Equal(OutboxPayload.ForEntity(accepted.BundleId), message.Payload);
    Assert.Equal(Now.UtcDateTime, message.CreatedAt);
  }

  [Fact]
  public async Task IngestDocumentAsync_TwoUploads_GetDifferentBundlesAndNumbers()
  {
    IngestionAccepted first = await _harness.UploadAsync("a.pdf");
    IngestionAccepted second = await _harness.UploadAsync("b.pdf");

    Assert.NotEqual(first.BundleId, second.BundleId);
    Assert.Equal((10423L, 10424L), (first.DocumentNumber, second.DocumentNumber));
  }

  [Fact]
  public async Task IngestDocumentAsync_ExistingBundle_KeepsItsNumberAllocatesNoneAndWritesNoBundleEventOrAclRows()
  {
    IngestionAccepted first = await _harness.UploadAsync("first.pdf");
    int aclCount = await Db.Acls.CountAsync(TestContext.Current.CancellationToken);

    IngestionAccepted second = await _harness.UploadAsync("second.pdf", first.BundleId, ["role_other", "user_alice"]);

    Assert.Equal((first.BundleId, 10423L), (second.BundleId, second.DocumentNumber));
    Assert.Equal(1, _harness.Numbers.Allocated);
    Assert.Equal(aclCount, await Db.Acls.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(1, await Db.OutboxMessages.CountAsync(TestContext.Current.CancellationToken));
    IngestionJob job = await Db.IngestionJobs.SingleAsync(j => j.Id == second.JobId, TestContext.Current.CancellationToken);
    Assert.Equal(first.BundleId, job.BundleId);
  }

  [Fact]
  public async Task IngestDocumentAsync_SameFileTwice_ReusesTheStoredFileAndTheSecondJobDoesNotOwnIt()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 same content");

    IngestionAccepted first = await _harness.UploadAsync("a.pdf", content: content);
    IngestionAccepted second = await _harness.UploadAsync("b.pdf", tokens: ["user_bob"], content: content);

    Assert.NotEqual(first.BundleId, second.BundleId);
    SourceFile file = await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken);
    IngestionJob secondJob = await Db.IngestionJobs.SingleAsync(j => j.Id == second.JobId, TestContext.Current.CancellationToken);
    Assert.Equal((file.Id, false, IngestionStage.Attach), (secondJob.SourceFileId, secondJob.OwnsSourceFile, secondJob.Stage));
    Assert.Equal(1, _harness.Storage.Uploads);
  }

  [Fact]
  public async Task IngestDocumentAsync_NonSeekableStream_IsBufferedAndStored()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 streamed");

    using (NonSeekableStream stream = new(content))
    {
      await _harness.Upload.IngestDocumentAsync(stream, "streamed.pdf", ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken);
    }

    SourceFile file = await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(content.Length, file.SizeBytes);
    Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(content)), file.ContentHash);
  }

  [Fact]
  public async Task IngestDocumentAsync_ExistingBundleWithoutAccess_ThrowsAndStoresNothing()
  {
    IngestionAccepted first = await _harness.UploadAsync("first.pdf");

    await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _harness.UploadAsync("second.pdf", first.BundleId, ["user_mallory"]));

    Db.ChangeTracker.Clear();
    Assert.Equal(1, await Db.SourceFiles.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(1, await Db.IngestionJobs.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(1, _harness.Storage.Uploads);
  }

  [Fact]
  public async Task IngestDocumentAsync_UnknownBundle_ThrowsKeyNotFoundExceptionAndStoresNothing()
  {
    await Assert.ThrowsAsync<KeyNotFoundException>(() => _harness.UploadAsync("test.pdf", Identity.FromGuid(Guid.NewGuid())));

    Db.ChangeTracker.Clear();
    Assert.Equal(0, await Db.SourceFiles.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, await Db.IngestionJobs.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, _harness.Storage.Uploads);
  }

  [Fact]
  public async Task IngestDocumentAsync_BundleIdIsASheetId_ThrowsKeyNotFoundException()
  {
    Identity bundleId = await _harness.IngestAsync("first.pdf");
    Identity sheetId = (await Db.Sheets.FirstAsync(s => s.BundleId == bundleId, TestContext.Current.CancellationToken)).Id;

    await Assert.ThrowsAsync<KeyNotFoundException>(() => _harness.UploadAsync("second.pdf", sheetId));
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public async Task IngestDocumentAsync_BlankUploadedBy_ThrowsArgumentExceptionAndStoresNothing(string uploadedBy)
  {
    ArgumentException ex = await Assert.ThrowsAsync<ArgumentException>(() => _harness.UploadAsync("test.pdf", uploadedBy: uploadedBy));

    Assert.Equal("uploadedBy", ex.ParamName);
    Assert.Equal(0, _harness.Storage.Uploads);
  }

  [Fact]
  public async Task IngestDocumentAsync_UploadedByTooLong_ThrowsArgumentException()
  {
    string uploadedBy = new('a', Sheet.MaxUploadedByLength + 1);

    ArgumentException ex = await Assert.ThrowsAsync<ArgumentException>(() => _harness.UploadAsync("test.pdf", uploadedBy: uploadedBy));

    Assert.Equal("uploadedBy", ex.ParamName);
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ,  ")]
  public async Task IngestDocumentAsync_NoUsableTokens_ThrowsArgumentException(string commaSeparatedTokens)
  {
    string[] tokens = commaSeparatedTokens.Length == 0 ? [] : commaSeparatedTokens.Split(',');

    ArgumentException ex = await Assert.ThrowsAsync<ArgumentException>(() => _harness.UploadAsync("test.pdf", tokens: tokens));

    Assert.Equal("tokens", ex.ParamName);
  }

  [Fact]
  public async Task IngestDocumentAsync_FileTooLarge_ThrowsArgumentException()
  {
    using (LengthOnlyStream stream = new(UploadValidator.MaxFileSizeBytes + 1))
    {
      await Assert.ThrowsAsync<ArgumentException>(() => _harness.Upload.IngestDocumentAsync(stream, "big.pdf", ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task IngestDocumentAsync_TransactionFails_RollsBackAndDeletesTheStoredBlob()
  {
    Mock<IDocumentNumberAllocator> numbers = new();
    numbers.Setup(n => n.NextAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("sequence unavailable"));
    DocumentIngestionService service = _harness.CreateUploadService(_harness.Storage, numbers.Object);

    using (MemoryStream stream = new(Encoding.UTF8.GetBytes("%PDF-1.4 rolled back")))
    {
      await Assert.ThrowsAsync<InvalidOperationException>(() => service.IngestDocumentAsync(stream, "test.pdf", ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken));
    }

    Assert.Equal(["blob-1"], _harness.Storage.Deletes);
    Assert.Empty(_harness.Storage.Keys);
    Db.ChangeTracker.Clear();
    Assert.Equal(0, await Db.SourceFiles.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, await Db.IngestionJobs.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, await Db.Bundles.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IngestDocumentAsync_TransactionFailsForAReusedFile_DeletesNoBlob()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 reused then rolled back");
    await _harness.UploadAsync("a.pdf", content: content);
    Mock<IDocumentNumberAllocator> numbers = new();
    numbers.Setup(n => n.NextAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("sequence unavailable"));
    DocumentIngestionService service = _harness.CreateUploadService(_harness.Storage, numbers.Object);

    using (MemoryStream stream = new(content))
    {
      await Assert.ThrowsAsync<InvalidOperationException>(() => service.IngestDocumentAsync(stream, "b.pdf", ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken));
    }

    Assert.Empty(_harness.Storage.Deletes);
  }

  public void Dispose() => _harness.Dispose();
}