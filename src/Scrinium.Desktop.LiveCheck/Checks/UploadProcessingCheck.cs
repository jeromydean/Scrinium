using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// ARCH-3b: a file uploaded through the window is processing after the API's <c>202 Accepted</c> and
/// listed on the Processing screen (UI-20), then done once the processing worker has made its sheets,
/// and a search then finds it.
/// </summary>
public sealed class UploadProcessingCheck : ILiveCheck
{
  public string Name => "upload-processing";

  public string Description => "an upload through the window goes Processing then Done, listed on the Processing screen, then search finds it";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    UploadViewModel uploads = session.ViewModel.Upload;
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string fileName = LiveUpload.FileNameFor(runId);
    int before = uploads.Uploads.Count;
    session.ViewModel.ShowProcessingCommand.Execute(null);

    Task sending = uploads.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { new LiveUploadSource(fileName, LiveUpload.SyntheticPdf(runId)) });
    await session.WaitForAsync(() => uploads.Uploads.Count > before, "the file in the upload list", ct);
    UploadItem item = uploads.Uploads[before];
    await session.WaitForAsync(() => item.State is not (UploadState.Waiting or UploadState.Uploading), "the API to accept the file", ct);
    await sending;

    // The first status check is a second after the 202, so the item is still processing here.
    LiveSession.Expect(item.State == UploadState.Processing, $"After the 202 the file is Processing (got {item.State}: {item.Message}).");
    await session.WaitForAsync(() => session.ViewModel.Processing.Rows.Any(r => r.FileName == fileName), "the Processing screen to list the file", ct);
    LiveSession.Expect(UploadRowsTexts(session).Contains(fileName), "The Processing screen shows the file.");
    session.SaveScreenshot("upload-processing");

    await session.WaitForAsync(() => item.State != UploadState.Processing, "processing to finish. Is the processing worker running?", ct);
    LiveSession.Expect(item.State == UploadState.Done, $"The file is Done after processing (got {item.State}: {item.Message}).");
    session.SaveScreenshot("upload-done");
    session.ViewModel.ShowSearchCommand.Execute(null);

    await SearchUntilFoundAsync(session, runId, ct);
    session.SaveScreenshot("upload-found");
  }

  private static List<string?> UploadRowsTexts(LiveSession session)
  {
    Dispatcher.UIThread.RunJobs();
    return session.Find<ListBox>("UploadRows").GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
  }

  // The Worker indexes the new sheets a moment after they are made; search again until it is done.
  private static async Task SearchUntilFoundAsync(LiveSession session, string runId, CancellationToken ct)
  {
    DateTimeOffset deadline = session.UtcNow + LiveUpload.IndexTimeout;
    TextBox searchBox = session.Find<TextBox>("SearchBox");
    while (true)
    {
      session.Click(searchBox);
      searchBox.Clear();
      session.TypeText(runId);
      session.PressKey(Key.Enter, PhysicalKey.Enter);
      await session.WaitForAsync(() => !session.ViewModel.Search.IsSearching, "the search to finish", ct);
      if (session.ViewModel.Search.Results.Count == 1)
      {
        return;
      }

      LiveSession.Expect(
        session.UtcNow < deadline,
        string.Format(CultureInfo.InvariantCulture, "Search did not find the upload after {0} s. Is the Worker running?", LiveUpload.IndexTimeout.TotalSeconds));
      await Task.Delay(TimeSpan.FromSeconds(1), ct);
    }
  }
}