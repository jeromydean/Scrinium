using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.ViewModels;
using Scrinium.Core.Ingestion;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-18: a fresh 3-page PDF holds a word on pages 1 and 3 only. A search for it lists "Matches on pages 1 and 3" on the
/// row and the matching pages and search time in the header; a click on page 3 opens the document there with the word
/// in the find box ("2 of 2"); Enter in the find box wraps to page 1 and F3 goes back to page 3; the strip marks pages 1
/// and 3; the rail's Open entry counts the open document. Saves the document tab in the light and the dark theme, to
/// compare with design/ui-revamp/03-document-tabs-*.png.
/// </summary>
public sealed class DocumentTabsCheck : ILiveCheck
{
  public string Name => "document-tabs";

  public string Description => "matching sheets on the row, only the search time in the header, a sheet click opens it with find, Enter and F3 move between matches, strip marks, rail badge";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string word = LiveUpload.FindWordFor(runId);
    LiveUpload upload = await LiveUpload.CreateAsync(
      session.ApiClient,
      runId,
      LiveUpload.FileNameFor(runId),
      LiveUpload.SyntheticPdfWithFindWord(runId),
      ContentTypes.Pdf,
      TimeProvider.System,
      ct);
    LiveSession.Expect(upload.SheetCount == LiveUpload.PageCount, $"The PDF became {LiveUpload.PageCount} sheets (got {upload.SheetCount}).");

    SearchViewModel search = session.ViewModel.Search;
    TextBox searchBox = session.Find<TextBox>("SearchBox");
    session.Click(searchBox);
    searchBox.Clear();
    session.TypeText(word);
    session.PressKey(Key.Enter, PhysicalKey.Enter);
    await session.WaitForAsync(() => !search.IsSearching && search.Results.Count == 1, "one result for the find word", ct);

    SearchResultItem item = search.Results[0];
    LiveSession.Expect(item.BundleId == upload.BundleId, "The result is the upload's bundle.");
    LiveSession.Expect(item.MatchingPages.Select(p => p.PageNumber).SequenceEqual(LiveUpload.FindWordPages), $"The row's matching sheets are 1 and 3 (got {string.Join(", ", item.MatchingPages.Select(p => p.PageNumber))}).");
    LiveSession.Expect(item.MatchingPagesText == "Matches on sheets 1 and 3", $"The row reads 'Matches on sheets 1 and 3' (got '{item.MatchingPagesText}').");
    string header = session.Find<TextBlock>("SearchTimeText").Text ?? string.Empty;
    session.Note("Header: " + header);
    LiveSession.Expect(header.Length > 2 && (char.IsAsciiDigit(header[0]) || header.StartsWith("< ", StringComparison.Ordinal)) && header.EndsWith(" s", StringComparison.Ordinal), $"The header shows only the search time, '0.21 s' (got '{header}').");

    Dispatcher.UIThread.RunJobs();
    Control links = session.Find<Control>("ResultMatchingPages");
    Button three = links.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => Equals(b.Content, "3"))
      ?? throw new LiveCheckFailedException("The row has no link to sheet 3.");
    LiveSession.Expect(AutomationProperties.GetName(three) == "Open sheet 3", "The sheet 3 link's accessible name is 'Open sheet 3'.");
    session.SaveScreenshot("document-tabs-results");
    session.Click(three);
    await session.WaitForAsync(
      () => session.ViewModel.Documents.ActiveDocument is { IsLoading: false, IsFinding: false, HasMatches: true } shown && shown.BundleId == upload.BundleId,
      "the bundle to open on sheet 3 with its matches",
      ct);

    DocumentViewModel viewer = session.ActiveDocument;
    LiveSession.Expect(viewer.CurrentIndex == 2, $"The link opens sheet 3 (got sheet {viewer.CurrentIndex + 1}).");
    LiveSession.Expect(session.ShownPage() == DocumentViewModel.DescribePage(2, upload.SheetCount), "The toolbar shows sheet 3.");
    LiveSession.Expect(viewer.FindText == word, $"The find box holds the search's word (got '{viewer.FindText}').");
    LiveSession.Expect(viewer.FindStatus == "2 of 2", $"Find reads '2 of 2' (got '{viewer.FindStatus}').");
    await session.WaitForAsync(() => viewer.Thumbnails.Count == upload.SheetCount, "the strip's entries", ct);
    Dispatcher.UIThread.RunJobs();
    string?[] marks = [.. Enumerable.Range(0, upload.SheetCount).Select(i => FindMark(session, i))];
    LiveSession.Expect(marks.SequenceEqual(["1", null, "2"]), $"The strip marks sheets 1 and 3 (got {string.Join(", ", marks.Select(m => m ?? "-"))}).");
    Border badge = session.Find<Border>("RailOpenBadge");
    string? badgeText = badge.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text;
    LiveSession.Expect(badge.IsEffectivelyVisible && badgeText == session.ViewModel.Documents.DocumentCount.ToString(CultureInfo.InvariantCulture), $"The rail's Open badge counts the open bundles (got '{badgeText}').");

    TextBox findBox = session.Find<TextBox>("FindInDocumentBox");
    session.Click(findBox);
    session.PressKey(Key.Enter, PhysicalKey.Enter);
    await session.WaitForAsync(() => viewer.CurrentIndex == 0 && !viewer.IsLoading, "sheet 1 after Enter in the find box (it wraps)", ct);
    LiveSession.Expect(viewer.FindStatus == "1 of 2", $"Find reads '1 of 2' (got '{viewer.FindStatus}').");
    session.PressKey(Key.F3, PhysicalKey.F3);
    await session.WaitForAsync(() => viewer.CurrentIndex == 2 && !viewer.IsLoading, "sheet 3 after F3", ct);
    LiveSession.Expect(viewer.FindStatus == "2 of 2", $"Find reads '2 of 2' after F3 (got '{viewer.FindStatus}').");

    await session.WaitForAsync(() => viewer.Thumbnails.All(t => t.Image is not null || t.HasFailed), "the strip's thumbnails", ct);
    session.Window.RequestedThemeVariant = ThemeVariant.Light;
    session.SaveScreenshot("document-tabs-light");
    session.Window.RequestedThemeVariant = ThemeVariant.Dark;
    session.SaveScreenshot("document-tabs-dark");
    session.Window.RequestedThemeVariant = null;
  }

  private static string? FindMark(LiveSession session, int index)
  {
    ItemsControl list = session.Find<ItemsControl>("ThumbnailList");
    Control container = list.ContainerFromIndex(index) ?? throw new LiveCheckFailedException($"Thumbnail {index + 1} is not shown.");
    Border mark = container.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "FindMark")
      ?? throw new LiveCheckFailedException($"Thumbnail {index + 1} has no find mark.");
    return mark.IsVisible ? mark.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text : null;
  }
}