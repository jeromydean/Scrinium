using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.ViewModels;
using Scrinium.Core.Ingestion;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Documents;
using Scrinium.Desktop.Views.Search;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-46: the quick filter row and the values that filter when clicked, against the running stack. It uploads a PDF whose
/// author is the run's own, filters it from the Type and Uploaded by buttons' lists (which stay open while choosing, close
/// with Escape and clear with the x), clicks the author on its row, which finds exactly that document without any words, and
/// clicks the uploader in the open document's Details, which shows the search filtered and keeps the document open.
/// </summary>
public sealed class QuickFiltersCheck : ILiveCheck
{
  public string Name => "quick-filters";

  public string Description => "The quick filter buttons' lists, and a click on an author in the results and on the uploader in Details";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string author = "Synthetic Author " + runId[..8];
    byte[] pdf = SyntheticPdf.CreateTextDocument(
      [[string.Format(CultureInfo.InvariantCulture, "Scrinium UI live check {0}", runId), "The page of the quick filters check."]],
      new SyntheticDocumentInfo(Title: "Synthetic quick filters check " + runId[..8], Author: author, Producer: "Scrinium synthetic PDF"));
    LiveUpload upload = await LiveUpload.CreateAsync(session.ApiClient, runId, LiveUpload.FileNameFor(runId), pdf, ContentTypes.Pdf, TimeProvider.System, ct);
    session.Reset();
    session.ViewModel.Documents.ActivateSearch();
    await session.SearchForAsync(upload, ct);
    SearchViewModel search = session.ViewModel.Search;
    await session.WaitForAsync(() => search.PendingFacets.IsCompleted && search.HasFacets, "the counts", ct);

    session.Note("Step: the Type button, over the preview.");
    search.SelectedResult = search.Results[0];
    await session.WaitForAsync(() => search.Preview.IsOpen && !search.Preview.IsLoading, "the preview", ct);
    Border types = Open(session, "QuickTypeFilter");
    await TickAsync(session, types, SearchFiltersViewModel.NoTypeName, ct);
    LiveSession.Expect(search.Results.Count == 1, "\"No type\" keeps the run's document.");
    LiveSession.Expect(search.QuickFilters.Type.Panel.IsOpen, "The list stays open after a choice.");
    LiveSession.Expect(search.QuickFilters.Type.Text == "Type: No type", $"The button shows the choice (got '{search.QuickFilters.Type.Text}').");
    SaveLightAndDark(session, "quick-filters-type");
    CloseWithEscape(session, types, "QuickTypeFilter");
    session.Click(Part<Button>(session, "QuickTypeFilter", "ClearButton"));
    await AppliedAsync(session, ct);
    LiveSession.Expect(search.Filters.ActiveCount == 0 && search.QuickFilters.Type.Text == "Type", "The x clears the Type filter.");

    session.Note("Step: the Date and Tags buttons.");
    foreach (string name in new[] { "QuickDateFilter", "QuickTagsFilter" })
    {
      Border list = Open(session, name);
      session.SaveScreenshot("quick-filters-" + name);
      CloseWithEscape(session, list, name);
    }

    session.Note("Step: Uploaded by Me.");
    Border uploaders = Open(session, "QuickUploadedByFilter");
    await TickAsync(session, uploaders, UploaderFilterOption.MeLabel, ct);
    LiveSession.Expect(search.Results.Count == 1 && search.QuickFilters.UploadedBy.Text == "Uploaded by: Me", "\"Me\" keeps the run's document.");
    session.SaveScreenshot("quick-filters-uploaded-by");
    CloseWithEscape(session, uploaders, "QuickUploadedByFilter");
    session.Click(Part<Button>(session, "QuickUploadedByFilter", "ClearButton"));
    await AppliedAsync(session, ct);

    session.Note("Step: the author on the row.");
    search.SelectedResult = null;
    Control row = session.Find<ListBox>("ResultsList").ContainerFromIndex(0) ?? throw new LiveCheckFailedException("The result row is not shown.");
    session.Click(Link(row, "Show documents by " + author));
    await AppliedAsync(session, ct);
    LiveSession.Expect(search.SelectedResult is null, "A click on the author doesn't select the row.");
    LiveSession.Expect(search.FilterChips.Select(c => c.Text).SequenceEqual(["Author: " + author]), $"The author shows as a chip ({string.Join(", ", search.FilterChips.Select(c => c.Text))}).");
    TextBox box = session.Find<TextBox>("SearchBox");
    session.Click(box);
    box.Clear();
    session.PressKey(Key.Enter, PhysicalKey.Enter);
    await session.WaitForAsync(() => search.Query.Length == 0 && !search.IsSearching && search.PendingFacets.IsCompleted, "the search by the author alone", ct);
    LiveSession.Expect(search.Results.Count == 1 && search.Results[0].BundleId == upload.BundleId, $"The author alone finds exactly the run's document ({search.Results.Count} results).");
    AuthorFilterOption? option = search.Filters.AuthorOptions.FirstOrDefault(o => o.Label == author);
    LiveSession.Expect(option is { IsSelected: true, Count: 1 }, $"The Author list has the author ticked with 1 document (got {option?.Count}).");
    session.SaveScreenshot("quick-filters-author");

    session.Note("Step: the uploader in Details.");
    session.Click(session.Find<ItemsControl>("FilterChips").GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == search.FilterChips[0].RemoveName));
    await AppliedAsync(session, ct);
    LiveSession.Expect(search.Filters.ActiveCount == 0, "Removing the chip clears its filter.");
    await session.OpenAsync(upload, ct);
    DocumentViewModel document = session.ActiveDocument;
    session.Click(session.Find<ToggleButton>("DetailsPanelButton"));
    await session.WaitForAsync(() => document.Inspector.Details is not null && session.Find<Control>("Inspector").IsEffectivelyVisible, "the document's facts", ct);
    session.SaveScreenshot("quick-filters-details");
    session.Click(session.Find<InspectorDetailsView>("InspectorDetails").GetVisualDescendants().OfType<DetailPartsPanel>()
      .SelectMany(p => p.Links).FirstOrDefault(b => b.CommandParameter is FilterLink { Kind: SearchFilterKind.UploadedBy })
      ?? throw new LiveCheckFailedException("Details has no uploader to click."));
    await session.ViewModel.PendingFilterSearch;
    await AppliedAsync(session, ct);
    LiveSession.Expect(session.ViewModel.Documents.IsSearchActive && search.QuickFilters.UploadedBy.Text == "Uploaded by: Me", $"The search is shown with the uploader's filter (got '{search.QuickFilters.UploadedBy.Text}').");
    LiveSession.Expect(session.ViewModel.Documents.Documents.Contains(document), "The document stays open.");
    session.Reset();
  }

  // A real click on the button, and its list once it is laid out with the focus in it.
  private static Border Open(LiveSession session, string name)
  {
    session.Click(Part<ToggleButton>(session, name, "OpenButton"));
    Border list = session.Find<QuickFilterButton>(name).GetLogicalDescendants().OfType<Popup>().Single().Child as Border
      ?? throw new LiveCheckFailedException($"{name} has no list.");
    LiveSession.Expect(list.IsEffectivelyVisible && TopLevel.GetTopLevel(list) is not null, $"{name} opens its list.");
    LiveSession.Expect(list.IsKeyboardFocusWithin, $"{name}'s list has the focus.");
    return list;
  }

  private static T Part<T>(LiveSession session, string button, string part)
    where T : Control
  {
    Dispatcher.UIThread.RunJobs();
    return session.Find<QuickFilterButton>(button).GetVisualDescendants().OfType<T>().Single(c => c.Name == part);
  }

  private static async Task TickAsync(LiveSession session, Border list, string label, CancellationToken ct)
  {
    Dispatcher.UIThread.RunJobs();
    LiveSession.ClickInPopup(list.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(c => Equals(c.Content, label))
      ?? throw new LiveCheckFailedException($"The list has no '{label}'."));
    await AppliedAsync(session, ct);
  }

  private static void CloseWithEscape(LiveSession session, Border list, string name)
  {
    TopLevel popup = TopLevel.GetTopLevel(list) ?? throw new LiveCheckFailedException($"{name}'s list is closed already.");
    popup.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
    Dispatcher.UIThread.RunJobs();
    LiveSession.Expect(TopLevel.GetTopLevel(list) is null || !list.IsEffectivelyVisible, $"Escape closes {name}'s list.");
    LiveSession.Expect(Part<ToggleButton>(session, name, "OpenButton").IsFocused, $"Escape gives the focus back to {name}.");
  }

  private static async Task AppliedAsync(LiveSession session, CancellationToken ct)
  {
    SearchViewModel search = session.ViewModel.Search;
    await session.WaitForAsync(() => search.PendingFilterApply.IsCompleted && !search.IsSearching && search.PendingFacets.IsCompleted, "the filter change to search", ct);
    LiveSession.Expect(search.SearchError is null, $"The filtered search succeeded (error: {search.SearchError}).");
  }

  private static Button Link(Control part, string toolTip)
  {
    Dispatcher.UIThread.RunJobs();
    return part.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && Equals(ToolTip.GetTip(b), toolTip))
      ?? throw new LiveCheckFailedException($"Nothing to click for '{toolTip}'.");
  }

  private static void SaveLightAndDark(LiveSession session, string name)
  {
    ThemeVariant? requested = session.Window.RequestedThemeVariant;
    try
    {
      foreach ((ThemeVariant variant, string suffix) in new[] { (ThemeVariant.Light, "-light"), (ThemeVariant.Dark, "-dark") })
      {
        session.Window.RequestedThemeVariant = variant;
        Dispatcher.UIThread.RunJobs();
        session.SaveScreenshot(name + suffix);
      }
    }
    finally
    {
      session.Window.RequestedThemeVariant = requested;
      Dispatcher.UIThread.RunJobs();
    }
  }
}