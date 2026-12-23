using Scrinium.Client.Api;
using Scrinium.Client.Processing;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests.Processing;

public class UploadRowViewModelTests
{
  [Fact]
  public void Constructor_Entry_ShowsItsFacts()
  {
    UploadEntry entry = UploadTestData.Entry("scan.pdf", stage: "OCR") with
    {
      Progress = new UploadProgress(3, 10),
      Stages = [new UploadStage("Received", "done"), new UploadStage("OCR", "active"), new UploadStage("Attach", "skipped")],
    };

    UploadRowViewModel row = new(entry);

    Assert.Equal(("scan.pdf", "PDF", "2.4 MB", "You", "Reading text (OCR)"), (row.FileName, row.TypeLabel, row.SizeText, row.UploadedByText, row.StatusText));
    Assert.Equal([new StageChipItem("Received", "done"), new StageChipItem("OCR 3/10", "active"), new StageChipItem("Attach", "skipped")], row.Stages);
    Assert.True(row.Stages[2].IsSkipped);
    Assert.Equal((true, false, false, false), (row.IsProcessing, row.IsFailed, row.IsSearchable, row.CanRetry));
  }

  [Fact]
  public void FileName_UploadTheCallerCannotRead_ShowsTheNoAccessText()
  {
    UploadRowViewModel row = new(UploadTestData.Entry() with { FileName = null, CanRead = false });

    Assert.Equal(UploadEntry.HiddenFileName, row.FileName);
  }

  [Fact]
  public void CanRetry_FailedOwnUpload_IsTrueUntilARetryRuns()
  {
    UploadRowViewModel row = new(UploadTestData.Entry(state: UploadEntry.FailedState));
    Assert.True(row.CanRetry);

    row.IsRetrying = true;

    Assert.False(row.CanRetry);
  }

  [Fact]
  public void Update_SameUpload_RaisesItsDerivedProperties()
  {
    UploadEntry entry = UploadTestData.Entry();
    UploadRowViewModel row = new(entry);
    List<string?> changed = [];
    row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    row.Update(entry with { State = UploadEntry.ReadyState, Stage = null, Indexed = true });

    Assert.True(row.IsSearchable);
    Assert.Contains(nameof(UploadRowViewModel.StatusText), changed);
    Assert.Contains(nameof(UploadRowViewModel.Stages), changed);
  }

  [Fact]
  public void Update_Unchanged_RaisesNothing()
  {
    UploadEntry entry = UploadTestData.Entry();
    UploadRowViewModel row = new(entry);
    int changed = 0;
    row.PropertyChanged += (_, _) => changed++;

    row.Update(entry with { });

    Assert.Equal(0, changed);
  }

  [Fact]
  public void Update_OtherUpload_ThrowsArgumentException()
  {
    UploadRowViewModel row = new(UploadTestData.Entry());

    Assert.Throws<ArgumentException>(() => row.Update(UploadTestData.Entry()));
  }

  [Fact]
  public void RetryError_Set_HasRetryError()
  {
    UploadRowViewModel row = new(UploadTestData.Entry()) { RetryError = "It is no longer failed." };

    Assert.True(row.HasRetryError);
  }
}