using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.Processing;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-20: the Processing screen against the real API. A good file and a damaged one are uploaded; the good
/// one's stage chips advance until it is searchable (Indexed), the damaged one fails with its reason, its
/// timeline shows the failure, and a real click on Retry restarts it, after which it fails again with the
/// same reason. Escape goes back to the search, whose results column is then measured at 1100 px (UI-27).
/// Saves processing, processing-failed and processing-results-1100.
/// </summary>
public sealed class ProcessingCheck : ILiveCheck
{
  private static readonly TimeSpan Timeout = LiveUpload.ProcessingTimeout + LiveUpload.IndexTimeout;

  public string Name => "processing";

  public string Description => "Processing screen: a good upload's stages reach Indexed, a damaged one fails with its reason and Retry fails it again; the results column at 1100 px";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    ProcessingViewModel processing = session.ViewModel.Processing;
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string goodName = LiveUpload.FileNameFor(runId);
    string badName = "scrinium-live-" + runId + "-damaged.pdf";

    session.Click(session.Find<Button>("RailProcessing"));
    LiveSession.Expect(session.ViewModel.IsProcessingShown && session.Find<Control>("ProcessingArea").IsVisible, "The rail's Processing shows the Processing screen.");
    LiveSession.Expect(!session.Find<Control>("DocumentDock").IsVisible, "The dock is hidden while Processing shows.");

    await session.ViewModel.Upload.UploadFilesCommand.ExecuteAsync(new IUploadSource[]
    {
      new LiveUploadSource(goodName, LiveUpload.SyntheticPdf(runId)),
      new LiveUploadSource(badName, DamagedPdf(runId)),
    });

    UploadRowViewModel good = await RowAsync(session, goodName, ct);
    UploadRowViewModel bad = await RowAsync(session, badName, ct);
    session.Note("Good upload: " + Chips(good));

    // The chips advance as the processing worker and the Worker go; Indexed comes last.
    HashSet<string> seen = [];
    await WaitAsync(session, () =>
    {
      seen.Add(Chips(good));
      return good.IsSearchable;
    }, "the good upload to become searchable (Indexed). Are the processing worker and the Worker running?", ct);
    LiveSession.Expect(good.Stages.All(s => s.IsDone), $"Every stage chip of the good upload is done: {Chips(good)}.");
    LiveSession.Expect(good.StatusText == UploadText.Searchable, $"The good upload says '{UploadText.Searchable}' (it says '{good.StatusText}').");
    session.Note("Chip states seen: " + string.Join(" | ", seen));
    session.SaveScreenshot("processing");

    await WaitAsync(session, () => bad.IsFailed, "the damaged upload to fail", ct);
    string reason = bad.StatusText;
    LiveSession.Expect(!string.IsNullOrWhiteSpace(reason) && reason != UploadText.Failed, $"The damaged upload says why it failed (it says '{reason}').");
    LiveSession.Expect(bad.Stages.Any(s => s.IsFailed), $"A stage chip of the damaged upload shows the failure: {Chips(bad)}.");
    LiveSession.Expect(bad.CanRetry, "The uploader may retry the damaged upload.");
    session.Note("Failure: " + reason);

    // Its timeline: received, then the failure.
    session.Click(RowControl(session, bad));
    await WaitAsync(session, () => processing.Timeline is { HasUpload: true } timeline && timeline.Title == badName, "the damaged upload's timeline", ct);
    List<string?> timelineTexts = Texts(session.Find<ItemsControl>("TimelineEntries"));
    LiveSession.Expect(timelineTexts.Contains(UploadText.Received), "The timeline starts with the receipt.");
    LiveSession.Expect(timelineTexts.Any(t => t?.StartsWith("Failed at ", StringComparison.Ordinal) == true), $"The timeline shows the failure ({string.Join("; ", timelineTexts)}).");
    session.SaveScreenshot("processing-failed");

    // A real click on Retry: the upload restarts and fails again with the same reason.
    Button retry = RowControl(session, bad).GetVisualDescendants().OfType<Button>().Single(b => b.Name == "UploadRetryButton");
    session.Click(retry);
    await WaitAsync(session, () => processing.Timeline.Entries.Any(e => e.Text == UploadText.Restarted) && bad.IsFailed && !bad.IsRetrying, "the retried upload to fail again", ct);
    LiveSession.Expect(bad.StatusText == reason, $"The retried upload fails with the same reason (it says '{bad.StatusText}').");
    LiveSession.Expect(bad.RetryError is null, $"The retry was accepted (it says '{bad.RetryError}').");
    session.Note("Timeline after retry: " + string.Join("; ", processing.Timeline.Entries.Select(e => e.Text)));

    // Escape goes back to the search as it was; its results column fits at the minimum width (UI-27).
    session.PressKey(Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape);
    LiveSession.Expect(session.ViewModel.IsDockShown, "Escape goes back to the search.");
    await session.SearchForUploadAsync(ct);
    session.Click(session.Find<ListBox>("ResultsList").ContainerFromIndex(0) ?? throw new LiveCheckFailedException("The result row is not shown."));
    await ResultsColumn.CheckAsync(session, "processing-results-1100", ct);
  }

  // Bytes that start like a PDF but are not one: the renderer rejects them.
  private static byte[] DamagedPdf(string runId) => Encoding.ASCII.GetBytes("%PDF-1.7\n% damaged on purpose " + runId + "\n1 0 obj << /Type /Catalog");

  private static async Task<UploadRowViewModel> RowAsync(LiveSession session, string fileName, CancellationToken ct)
  {
    await WaitAsync(session, () => session.ViewModel.Processing.Rows.Any(r => r.FileName == fileName), "the Processing screen to list " + fileName, ct);
    return session.ViewModel.Processing.Rows.First(r => r.FileName == fileName);
  }

  private static string Chips(UploadRowViewModel row) => string.Join(" ", row.Stages.Select(s => s.Text + ":" + s.State));

  private static Control RowControl(LiveSession session, UploadRowViewModel row)
  {
    Dispatcher.UIThread.RunJobs();
    ListBox rows = session.Find<ListBox>("UploadRows");
    return rows.ContainerFromItem(row) ?? throw new LiveCheckFailedException("The upload's row is not shown: " + row.FileName);
  }

  private static List<string?> Texts(Control control)
  {
    Dispatcher.UIThread.RunJobs();
    return control.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
  }

  // Processing and indexing take longer than LiveSession's usual wait.
  private static async Task WaitAsync(LiveSession session, Func<bool> condition, string what, CancellationToken ct)
  {
    DateTimeOffset deadline = session.UtcNow + Timeout;
    while (!condition() && session.UtcNow < deadline)
    {
      Dispatcher.UIThread.RunJobs();
      await Task.Delay(TimeSpan.FromMilliseconds(200), ct);
    }

    Dispatcher.UIThread.RunJobs();
    LiveSession.Expect(condition(), string.Format(CultureInfo.InvariantCulture, "Timed out after {0} s waiting for {1}.", Timeout.TotalSeconds, what));
  }
}