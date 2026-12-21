using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class IngestionJobTests
{
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 20, 9, 0, 0, TimeSpan.FromHours(1));

  [Fact]
  public void Create_OwnsTheFile_StartsAtSplitDueAtOnce()
  {
    Identity id = NewId();
    Identity fileId = NewId();
    Identity bundleId = NewId();

    IngestionJob job = IngestionJob.Create(id, fileId, bundleId, ownsSourceFile: true, ContentTypes.Pdf, UploadedAt, "alice");

    Assert.Equal((id, fileId, bundleId, true), (job.Id, job.SourceFileId, job.BundleId, job.OwnsSourceFile));
    Assert.Equal((IngestionStage.Split, 0), (job.Stage, job.Attempts));
    Assert.Equal((UploadedAt, "alice"), (job.UploadedAt, job.UploadedBy));
    Assert.Equal(UploadedAt.UtcDateTime, job.NotBefore);
    Assert.Equal(DateTimeKind.Utc, job.NotBefore.Kind);
    Assert.Equal((UploadedAt.UtcDateTime, UploadedAt.UtcDateTime), (job.CreatedAt, job.UpdatedAt));
    Assert.Null(job.LockedBy);
    Assert.Null(job.LockedUntil);
    Assert.Null(job.LastError);
    Assert.Null(job.RejectionReason);
  }

  [Fact]
  public void Create_OwnsAFileThatNeedsConversion_StartsAtConvert()
  {
    IngestionJob job = IngestionJob.Create(NewId(), NewId(), NewId(), ownsSourceFile: true, ContentTypes.Docx, UploadedAt, "alice");

    Assert.Equal(IngestionStage.Convert, job.Stage);
  }

  [Fact]
  public void Create_NullContentType_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => IngestionJob.Create(NewId(), NewId(), NewId(), true, null!, UploadedAt, "alice"));
  }

  [Fact]
  public void Create_ReusesAnotherUploadsFile_StartsAtAttach()
  {
    IngestionJob job = IngestionJob.Create(NewId(), NewId(), NewId(), ownsSourceFile: false, ContentTypes.Pdf, UploadedAt, "alice");

    Assert.Equal(IngestionStage.Attach, job.Stage);
  }

  [Theory]
  [InlineData("")]
  [InlineData("  ")]
  public void Create_BlankUploader_ThrowsArgumentException(string uploadedBy)
  {
    ArgumentException ex = Assert.Throws<ArgumentException>(() => IngestionJob.Create(NewId(), NewId(), NewId(), true, ContentTypes.Pdf, UploadedAt, uploadedBy));

    Assert.Equal("uploadedBy", ex.ParamName);
  }

  [Fact]
  public void Create_UploaderTooLong_ThrowsArgumentException()
  {
    string uploadedBy = new('a', IngestionJob.MaxUploadedByLength + 1);

    Assert.Throws<ArgumentException>(() => IngestionJob.Create(NewId(), NewId(), NewId(), true, ContentTypes.Pdf, UploadedAt, uploadedBy));
  }

  [Fact]
  public void Create_NullId_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => IngestionJob.Create(null!, NewId(), NewId(), true, ContentTypes.Pdf, UploadedAt, "alice"));
  }

  [Fact]
  public void TruncateError_LongError_IsCutToTheStoredLength()
  {
    Assert.Equal(IngestionJob.MaxErrorLength, IngestionJob.TruncateError(new string('x', IngestionJob.MaxErrorLength + 1)).Length);
    Assert.Equal("short", IngestionJob.TruncateError("short"));
  }

  [Fact]
  public void TruncateRejectionReason_LongReason_IsCutToTheStoredLength()
  {
    Assert.Equal(IngestionJob.MaxRejectionReasonLength, IngestionJob.TruncateRejectionReason(new string('x', 600)).Length);
  }

  private static Identity NewId() => Identity.FromGuid(Guid.NewGuid());
}