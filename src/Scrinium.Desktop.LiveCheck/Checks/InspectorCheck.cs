using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Scrinium.Client.Inspecting;
using Scrinium.Client.ViewModels;
using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-14: the inspector of a document tab against the running stack. It uploads a PDF with a known
/// title and author, opens it, opens the inspector with the details toggle, and checks the title,
/// the document facts, the file metadata from Tika, the page text (following a page flip, and
/// copied with the button that then says "Copied", UI-37) and the access summary, with screenshots in light and dark.
/// </summary>
public sealed class InspectorCheck : ILiveCheck
{
  private const string Author = "Scrinium Live Check";

  public string Name => "inspector";

  public string Description => "the inspector shows an uploaded PDF's title, author, facts, sheet text (following the sheet) and access summary";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string title = "Synthetic inspector check " + runId[..8];
    byte[] pdf = SyntheticPdf.CreateTextDocument(
      [
        [string.Format(CultureInfo.InvariantCulture, "Scrinium UI live check {0}", runId), "First page of the inspector check."],
        [string.Format(CultureInfo.InvariantCulture, "Scrinium UI live check {0}", runId), "Second page of the inspector check."],
      ],
      new SyntheticDocumentInfo(Title: title, Author: Author, Producer: "Scrinium synthetic PDF"));
    LiveUpload upload = await LiveUpload.CreateAsync(session.ApiClient, runId, LiveUpload.FileNameFor(runId), pdf, ContentTypes.Pdf, TimeProvider.System, ct);
    LiveSession.Expect(upload.SheetCount == 2, $"The PDF became 2 sheets (got {upload.SheetCount}).");

    await session.OpenAsync(upload, ct);
    DocumentViewModel document = session.ActiveDocument;
    await session.WaitForAsync(() => document.Inspector.Details is not null, "the bundle's facts", ct);
    string expectedTab = upload.DocumentNumber.ToString(CultureInfo.InvariantCulture) + " · " + title;
    LiveSession.Expect(document.Title == expectedTab, $"The tab reads '{expectedTab}' (got '{document.Title}').");

    ToggleButton details = session.Find<ToggleButton>("DetailsPanelButton");
    session.Click(details);
    await session.WaitForAsync(() => session.Find<Control>("Inspector").IsEffectivelyVisible, "the inspector to open", ct);
    string shownTitle = session.Find<TextBlock>("InspectorTitleText").Text ?? string.Empty;
    LiveSession.Expect(shownTitle == title, $"The inspector's title is the PDF's title '{title}' (got '{shownTitle}').");
    session.Note("Status: " + session.Find<TextBlock>("InspectorStatusText").Text);

    InspectorRow? number = document.Inspector.DocumentRows.FirstOrDefault(r => r.Label == "Number");
    LiveSession.Expect(number?.Value == upload.DocumentNumber.ToString(CultureInfo.InvariantCulture), "The Number row is the document number.");
    LiveSession.Expect(document.Inspector.DocumentRows.Any(r => r.Label == "File" && r.Value.StartsWith(upload.FileName + " · ", StringComparison.Ordinal)), "The File row names the uploaded file and its size.");
    LiveSession.Expect(document.Inspector.DocumentRows.Any(r => r.Label == "Uploaded" && r.Value.EndsWith(" by you", StringComparison.Ordinal)), "The Uploaded row says 'by you'.");
    LiveSession.Expect(document.Inspector.MetadataRows.Contains(new InspectorRow("Title", title)), "The file metadata shows the title.");
    LiveSession.Expect(document.Inspector.MetadataRows.Contains(new InspectorRow("Author", Author)), $"The file metadata shows the author '{Author}'.");
    foreach (InspectorRow row in document.Inspector.MetadataRows)
    {
      session.Note("Metadata: " + row.Label + " = " + row.Value);
    }

    session.Window.RequestedThemeVariant = ThemeVariant.Light;
    Dispatcher.UIThread.RunJobs();
    session.SaveScreenshot("inspector-light");
    session.Window.RequestedThemeVariant = ThemeVariant.Dark;
    Dispatcher.UIThread.RunJobs();
    session.SaveScreenshot("inspector-dark");
    session.Window.RequestedThemeVariant = null;

    // Docked from here on (UI-38): turning the page is a click elsewhere, which closes a flyout.
    session.Click(session.Find<Button>("DetailsPinButton"));
    LiveSession.Expect(document.DetailsPanel.IsDocked, "The pin docks the inspector beside the sheet.");

    session.Click(session.Find<Button>("InspectorTabText"));
    await session.WaitForAsync(() => document.Inspector.PageText.Contains("First page of the inspector check.", StringComparison.Ordinal), "sheet 1's text in the Text tab", ct);
    LiveSession.Expect(document.Inspector.PageTextSource == InspectorFormat.FromTextLayer, $"Sheet 1's text comes from the text layer (got '{document.Inspector.PageTextSource}').");

    Button copy = session.Find<Button>("CopyPageTextButton");
    double copyWidth = copy.Bounds.Width;
    session.SaveScreenshot("inspector-copy");
    session.Click(copy);
    await session.WaitForAsync(() => copy.Content as string == "Copied", "the Copy button to say 'Copied'", ct);
    session.SaveScreenshot("inspector-copied");
    LiveSession.Expect(Math.Abs(copy.Bounds.Width - copyWidth) < 0.5, $"The Copy button keeps its width ({copyWidth} before, {copy.Bounds.Width} after).");
    await session.WaitForAsync(() => copy.Content as string == "Copy", "the button to say 'Copy' again", ct);

    // Focus is on the tab just clicked, where the arrows move between tabs; the toolbar turns the page.
    session.Click(session.Find<Button>("NextPageButton"));
    await session.WaitForAsync(() => document.Inspector.PageText.Contains("Second page of the inspector check.", StringComparison.Ordinal), "sheet 2's text after the next sheet button", ct);
    session.SaveScreenshot("inspector-text");

    session.Click(session.Find<Button>("InspectorTabAccess"));
    string sentence = session.Find<TextBlock>("AccessSentenceText").Text ?? string.Empty;
    session.Note("Access: " + sentence);
    LiveSession.Expect(sentence.StartsWith("Shared with ", StringComparison.Ordinal), $"The Access tab reads 'Shared with …' (got '{sentence}').");

    session.Click(details);
    LiveSession.Expect(!document.DetailsPanel.IsOpen, "The details toggle closes the inspector.");
  }
}