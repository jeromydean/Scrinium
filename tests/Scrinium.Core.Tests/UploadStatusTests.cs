using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

// Only the repository moves a job to Done or Failed, so the state and error mapping is tested through
// StateOf and ErrorOf, which From uses; the end-to-end states are covered by DocumentEndpointTests.
public class UploadStatusTests
{
  private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
  private static readonly string[] AliceTokens = ["user_alice"];

  [Fact]
  public void From_UnfinishedJobAndAccessToTheBundle_IsProcessingWithTheBundlesNumber()
  {
    Bundle bundle = CreateBundle("user_alice");
    IngestionJob job = IngestionJob.Create(NewId(), NewId(), bundle.Id, true, ContentTypes.Pdf, Now, "alice");

    UploadStatus? status = UploadStatus.From(job, bundle, AliceTokens, "alice");

    Assert.Equal(new UploadStatus(job.Id, bundle.Id, 42, IngestionState.Processing, null), status);
  }

  [Theory]
  [InlineData(IngestionStage.Split, IngestionState.Processing)]
  [InlineData(IngestionStage.Extract, IngestionState.Processing)]
  [InlineData(IngestionStage.Attach, IngestionState.Processing)]
  [InlineData(IngestionStage.Done, IngestionState.Ready)]
  [InlineData(IngestionStage.Failed, IngestionState.Failed)]
  public void StateOf_Stage_MapsToWhatTheUploaderSees(IngestionStage stage, IngestionState expected)
  {
    Assert.Equal(expected, UploadStatus.StateOf(stage));
  }

  [Fact]
  public void ErrorOf_FailedWithAReason_ShowsTheReason()
  {
    Assert.Equal("No pages were found in a.pdf.", UploadStatus.ErrorOf(IngestionState.Failed, "No pages were found in a.pdf."));
  }

  [Fact]
  public void ErrorOf_FailedWithoutAReason_HidesTheDetails()
  {
    Assert.Equal(UploadStatus.GenericError, UploadStatus.ErrorOf(IngestionState.Failed, null));
  }

  [Theory]
  [InlineData(IngestionState.Processing)]
  [InlineData(IngestionState.Ready)]
  public void ErrorOf_NotFailed_IsNull(IngestionState state)
  {
    Assert.Null(UploadStatus.ErrorOf(state, "ignored"));
  }

  [Fact]
  public void From_NoAccessToTheBundle_ReturnsNull()
  {
    Bundle bundle = CreateBundle("user_bob");
    IngestionJob job = IngestionJob.Create(NewId(), NewId(), bundle.Id, true, ContentTypes.Pdf, Now, "alice");

    Assert.Null(UploadStatus.From(job, bundle, AliceTokens, "alice"));
  }

  [Fact]
  public void From_BundleGone_TheUploaderStillSeesTheJobWithoutANumber()
  {
    IngestionJob job = IngestionJob.Create(NewId(), NewId(), NewId(), true, ContentTypes.Pdf, Now, "alice");

    UploadStatus? status = UploadStatus.From(job, null, AliceTokens, "alice");

    Assert.NotNull(status);
    Assert.Null(status.DocumentNumber);
    Assert.Equal(job.BundleId, status.BundleId);
  }

  [Theory]
  [InlineData("bob")]
  [InlineData(null)]
  public void From_BundleGone_AnyoneElseGetsNothing(string? subject)
  {
    IngestionJob job = IngestionJob.Create(NewId(), NewId(), NewId(), true, ContentTypes.Pdf, Now, "alice");

    Assert.Null(UploadStatus.From(job, null, AliceTokens, subject));
  }

  private static Bundle CreateBundle(string token)
  {
    Bundle bundle = Bundle.Create(NewId(), 42, Now, "alice");
    bundle.SetAllowedAccessTokens([token]);
    return bundle;
  }

  private static Identity NewId() => Identity.FromGuid(Guid.NewGuid());
}