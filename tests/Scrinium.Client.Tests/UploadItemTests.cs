using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class UploadItemTests
{
  [Theory]
  [InlineData(UploadState.Waiting, true, false, false)]
  [InlineData(UploadState.Uploading, true, false, false)]
  [InlineData(UploadState.Processing, true, false, false)]
  [InlineData(UploadState.Done, false, true, false)]
  [InlineData(UploadState.Failed, false, false, true)]
  public void State_Each_SetsTheIconFlags(UploadState state, bool active, bool done, bool failed)
  {
    UploadItem item = new("scan.pdf") { State = state };

    Assert.Equal(active, item.IsActive);
    Assert.Equal(done, item.IsDone);
    Assert.Equal(failed, item.IsFailed);
  }

  [Fact]
  public void State_Changed_RaisesTheIconFlagsChanged()
  {
    UploadItem item = new("scan.pdf");
    List<string?> changed = [];
    item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    item.State = UploadState.Done;

    Assert.Contains(nameof(UploadItem.IsActive), changed);
    Assert.Contains(nameof(UploadItem.IsDone), changed);
    Assert.Contains(nameof(UploadItem.IsFailed), changed);
  }
}