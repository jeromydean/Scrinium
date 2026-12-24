using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.Inspecting;
using Scrinium.Client.ViewModels;
using Scrinium.Core.Ingestion;
using Scrinium.Desktop.Views.Documents;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-42: the file metadata window against the running stack. It uploads a PDF with a known title and author, opens the
/// window from the inspector, finds the author, copies it with Ctrl+C, and closes the window with Esc, with screenshots
/// in light and dark.
/// </summary>
public sealed class FileMetadataCheck : ILiveCheck
{
  private const string Author = "Scrinium Metadata Check";

  public string Name => "file-metadata";

  public string Description => "the file metadata window lists an uploaded PDF's keys, finds the author and copies it";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    byte[] pdf = SyntheticPdf.CreateTextDocument(
      [[string.Format(CultureInfo.InvariantCulture, "Scrinium UI live check {0}", runId)]],
      new SyntheticDocumentInfo(Title: "Synthetic metadata check " + runId[..8], Author: Author, Producer: "Scrinium synthetic PDF"));
    LiveUpload upload = await LiveUpload.CreateAsync(session.ApiClient, runId, LiveUpload.FileNameFor(runId), pdf, ContentTypes.Pdf, TimeProvider.System, ct);
    await session.OpenAsync(upload, ct);
    DocumentViewModel document = session.ActiveDocument;
    session.PinDetails();
    await session.WaitForAsync(() => document.Inspector.HasMetadata, "the file's metadata", ct);

    Button link = session.Find<Button>("ShowAllMetadataButton");
    link.BringIntoView();
    session.Click(link);
    await session.WaitForAsync(() => session.Window.OwnedWindows.OfType<FileMetadataWindow>().Any(), "the file metadata window", ct);
    FileMetadataWindow window = session.Window.OwnedWindows.OfType<FileMetadataWindow>().Single();
    FileMetadataViewModel metadata = window.DataContext as FileMetadataViewModel ?? throw new LiveCheckFailedException("The window has no metadata.");
    LiveSession.Expect(metadata.Rows.Count == document.Inspector.MetadataKeyCount, $"The window lists all {document.Inspector.MetadataKeyCount} keys ({metadata.Rows.Count}).");
    session.Note($"{link.Content}: {metadata.CountText}");
    window.RequestedThemeVariant = ThemeVariant.Light;
    Dispatcher.UIThread.RunJobs();
    session.SaveScreenshotOf(window, "file-metadata-light");
    window.RequestedThemeVariant = ThemeVariant.Dark;
    Dispatcher.UIThread.RunJobs();
    session.SaveScreenshotOf(window, "file-metadata-dark");

    // The find box has the focus when the window opens.
    window.KeyTextInput(Author);
    await session.WaitForAsync(() => metadata.MatchCount < metadata.Rows.Count && metadata.MatchCount > 0, "the find box to narrow the keys to the author", ct);
    DataGridRow row = window.GetVisualDescendants().OfType<DataGridRow>()
      .FirstOrDefault(r => r.IsVisible && r.DataContext is FileMetadataRow { Name: "Author" }) ?? throw new LiveCheckFailedException("The grid shows no Author row.");
    Point point = row.TranslatePoint(new Point(40, row.Bounds.Height / 2), window) ?? throw new LiveCheckFailedException("The Author row is not in the window.");
    window.MouseDown(point, MouseButton.Left);
    window.MouseUp(point, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
    window.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");
    Dispatcher.UIThread.RunJobs();
    string? copied = window.Clipboard is IClipboard clipboard ? await clipboard.TryGetTextAsync() : null;
    LiveSession.Expect(copied == "Author\t" + Author, $"Ctrl+C copied the author's row (got '{copied}').");
    session.SaveScreenshotOf(window, "file-metadata-found");

    LiveSession.PressKeyIn(window, Key.Escape, PhysicalKey.Escape);
    LiveSession.Expect(session.Window.OwnedWindows.Count == 0, "Esc closes the window.");
  }
}