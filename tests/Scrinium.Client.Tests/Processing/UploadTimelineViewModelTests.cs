using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests.Processing;

public class UploadTimelineViewModelTests
{
  private readonly UploadTimelineViewModel _timeline = new(TimeZoneInfo.Utc);

  [Fact]
  public void Show_Processing_HasProgressAndNoActions()
  {
    UploadEntry entry = UploadTestData.Entry(stage: "OCR") with { Progress = new UploadProgress(19, 38) };

    _timeline.Show(new UploadDetails(entry, []));

    Assert.True(_timeline.HasUpload);
    Assert.Equal("a.pdf", _timeline.Title);
    Assert.Equal("Reading text (OCR)", _timeline.StepText);
    Assert.True(_timeline.HasProgress);
    Assert.Equal(50, _timeline.ProgressPercent);
    Assert.Equal((false, false, false), (_timeline.CanOpen, _timeline.CanRetry, _timeline.IsFailed));
  }

  [Fact]
  public void Show_ReadyUploadTheCallerCannotRead_HidesTheNameAndCannotOpen()
  {
    UploadEntry entry = UploadTestData.Entry(state: UploadEntry.ReadyState, stage: null, indexed: true) with { FileName = null, CanRead = false };

    _timeline.Show(new UploadDetails(entry, []));

    Assert.Equal(UploadEntry.HiddenFileName, _timeline.Title);
    Assert.False(_timeline.CanOpen);
  }

  [Fact]
  public void Show_Ready_CanOpen()
  {
    _timeline.Show(new UploadDetails(UploadTestData.Entry(state: UploadEntry.ReadyState, stage: null, indexed: true), []));

    Assert.True(_timeline.CanOpen);
    Assert.False(_timeline.HasProgress);
  }

  [Fact]
  public void Show_ReadyWithoutBundle_CannotOpen()
  {
    _timeline.Show(new UploadDetails(UploadTestData.Entry(state: UploadEntry.ReadyState, stage: null) with { DocumentNumber = null }, []));

    Assert.False(_timeline.CanOpen);
  }

  [Fact]
  public void Show_Failed_CanRetryAndSaysWhy()
  {
    _timeline.Show(new UploadDetails(UploadTestData.Entry(state: UploadEntry.FailedState), []));

    Assert.Equal((true, true, "The PDF is damaged."), (_timeline.IsFailed, _timeline.CanRetry, _timeline.ErrorText));
  }

  [Fact]
  public void ShowError_AfterShow_KeepsTheUploadAndSaysWhy()
  {
    _timeline.Show(new UploadDetails(UploadTestData.Entry(), []));

    _timeline.ShowError("The API cannot be reached.");

    Assert.True(_timeline.HasUpload);
    Assert.Equal("The API cannot be reached.", _timeline.LoadError);
    Assert.True(_timeline.HasLoadError);
  }

  [Fact]
  public void Clear_AfterShow_ShowsNothing()
  {
    _timeline.Show(new UploadDetails(UploadTestData.Entry(), []));

    _timeline.Clear();

    Assert.False(_timeline.HasUpload);
    Assert.Empty(_timeline.Entries);
    Assert.Null(_timeline.Summary);
  }
}