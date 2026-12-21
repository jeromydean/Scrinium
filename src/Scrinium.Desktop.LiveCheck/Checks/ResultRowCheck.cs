using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-9 and ING-5: the upload's result row shows its thumbnail, the facts and a snippet of page 1's text (read by Tika)
/// with the run id highlighted, carries an accessible name, and the filter panel's file type and upload date filters keep
/// or drop it on the real server.
/// </summary>
public sealed class ResultRowCheck : ILiveCheck
{
  public string Name => "result-row";

  public string Description => "the row shows thumbnail, facts, a snippet with the run id highlighted and accessible name; filters keep or drop it";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveUpload upload = session.Upload;
    SearchViewModel search = session.ViewModel.Search;

    await session.SearchForUploadAsync(ct);
    SearchResultItem item = search.Results[0];
    await session.WaitForAsync(() => item.Image is not null || item.HasFailed, "the row's thumbnail to load", ct);
    LiveSession.Expect(!item.HasFailed, "The row's thumbnail loaded.");

    Control row = Row(session);
    LiveSession.Expect(row.GetVisualDescendants().OfType<Image>().Any(i => i.Source is Bitmap), "The row shows the thumbnail image.");

    DateTimeOffset now = TimeZoneInfo.ConvertTime(session.UtcNow, TimeZoneInfo.Local);
    string today = now.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    string expectedDetail = string.Format(CultureInfo.InvariantCulture, "Page 1 · {0} · Uploaded {1}", upload.FileName, today);
    LiveSession.Expect(item.Detail == expectedDetail, $"The row's facts read '{expectedDetail}' (got '{item.Detail}').");

    session.Note("Snippet: " + string.Concat(item.Snippet.Select(p => p.Match ? "[" + p.Text + "]" : p.Text)));
    // ING-5: every page of the run's PDF names the run in its text layer, which Tika reads, so the row shows
    // a snippet of page 1's text with the run id highlighted.
    LiveSession.Expect(
      item.Snippet.Any(p => p.Match && p.Text.Contains(upload.RunId, StringComparison.OrdinalIgnoreCase)),
      "The row's snippet highlights the run id from the page's text.");
    SnippetTextBlock snippet = row.GetVisualDescendants().OfType<SnippetTextBlock>().Single();
    LiveSession.Expect(snippet.IsVisible, "The row shows its snippet line.");

    string? accessibleName = AutomationProperties.GetName(row);
    session.Note("Accessible name: " + accessibleName);
    LiveSession.Expect(
      accessibleName == string.Format(CultureInfo.InvariantCulture, "Document {0}, page 1, {1}, uploaded {2}", upload.DocumentNumber, upload.FileName, now.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)),
      "The row's accessible name is built from the facts.");
    session.SaveScreenshot("result-row");

    // Filters: PDF and "uploaded from yesterday" (the server compares UTC days, SEARCH-6) keep the row.
    session.Click(session.Find<ToggleButton>("FiltersButton"));
    LiveSession.Expect(session.Find<Border>("FiltersPanel").IsVisible, "Clicking Filters shows the panel.");
    session.Click(FileTypeCheckBox(session, "PDF"));
    session.Find<CalendarDatePicker>("FilterUploadedFrom").SelectedDate = now.Date.AddDays(-1);
    await SearchAgainAsync(session, ct);
    LiveSession.Expect(search.Results.Count == 1, "PDF and 'uploaded from yesterday' keep the row.");
    LiveSession.Expect(session.Find<ToggleButton>("FiltersButton").Content as string == "Filters (2)", "The button reads 'Filters (2)'.");
    session.SaveScreenshot("result-row-filters");

    session.Find<CalendarDatePicker>("FilterUploadedFrom").SelectedDate = null;
    session.Find<CalendarDatePicker>("FilterUploadedTo").SelectedDate = new DateTime(2000, 1, 1);
    await SearchAgainAsync(session, ct);
    LiveSession.Expect(search.Results.Count == 0, "'Uploaded to 2000-01-01' drops the row.");
    LiveSession.Expect(session.Find<TextBlock>("ResultSummaryText").Text == "No documents found.", "The summary reads 'No documents found.'.");

    session.Click(session.Find<Button>("ClearFiltersButton"));
    await session.WaitForAsync(() => !search.IsSearching && search.Results.Count == 1, "the row to come back after Clear filters", ct);
    LiveSession.Expect(search.Filters.ActiveCount == 0, "Clear filters empties every filter.");
  }

  private static async Task SearchAgainAsync(LiveSession session, CancellationToken ct)
  {
    SearchViewModel search = session.ViewModel.Search;
    session.Click(session.Find<TextBox>("SearchBox"));
    session.PressKey(Key.Enter, PhysicalKey.Enter);
    await session.WaitForAsync(() => !search.IsSearching, "the filtered search to answer", ct);
    LiveSession.Expect(search.SearchError is null, $"The filtered search succeeded (error: {search.SearchError}).");
  }

  private static Control Row(LiveSession session)
  {
    Dispatcher.UIThread.RunJobs();
    return session.Find<ListBox>("ResultsList").ContainerFromIndex(0)
      ?? throw new LiveCheckFailedException("The result row is not shown.");
  }

  private static CheckBox FileTypeCheckBox(LiveSession session, string label)
  {
    Dispatcher.UIThread.RunJobs();
    return session.Find<ItemsControl>("FilterFileTypes").GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(c => Equals(c.Content, label))
      ?? throw new LiveCheckFailedException($"The filter panel has no '{label}' check box.");
  }
}