using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-38: the search filters, Pages and Details against the running stack. Each opens over the content, which keeps its
/// size, closes on a click elsewhere, and Pages and Details dock when pinned; a screenshot of each state.
/// The page itself is drawn by a web view: <see cref="PanelsWebViewCheck"/> looks at the flyouts over the real one.
/// </summary>
public sealed class PanelsCheck : ILiveCheck
{
  public string Name => "panels";

  public string Description => "the filters, Pages and Details open over the content, close on a click elsewhere and on Escape, and Pages and Details dock when pinned; a screenshot of each state";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    try
    {
      await FiltersAsync(session, ct);
      await DocumentAsync(session, ct);
    }
    finally
    {
      // The checks of a run share one preferences file.
      session.Reset();
    }
  }

  private static async Task FiltersAsync(LiveSession session, CancellationToken ct)
  {
    SearchViewModel search = session.ViewModel.Search;
    SidePanelState filters = search.Filters.Panel;
    await session.SearchForUploadAsync(ct);
    ListBox results = session.Find<ListBox>("ResultsList");
    double width = results.Bounds.Width;
    LiveSession.Expect(!filters.IsOpen, "The filters start closed.");

    session.Click(session.Find<ToggleButton>("FiltersButton"));
    LiveSession.Expect(filters.IsFlyout, "The Filters button opens the panel over the results.");
    LiveSession.Expect(Same(results.Bounds.Width, width), $"The results keep their width ({width} px, now {results.Bounds.Width}).");
    Control panel = session.Find<Control>("FiltersPanel");
    Control area = session.Find<Control>("ContentArea");
    LiveSession.Expect(Same(panel.Bounds.Width, area.Bounds.Width), $"The filters are as wide as the area under the top bar ({area.Bounds.Width} px, now {panel.Bounds.Width}).");
    session.SaveScreenshot("panels-filters-flyout");

    session.Click(session.Find<TextBox>("SearchBox"));
    LiveSession.Expect(!filters.IsOpen, "A click elsewhere closes the filters.");

    session.Click(session.Find<Button>("RailSearch"));
    LiveSession.Expect(filters.IsFlyout, "Search on the rail opens the filters while the search is shown.");
    session.PressKey(Key.Escape, PhysicalKey.Escape);
    LiveSession.Expect(!filters.IsOpen && search.Results.Count == 1, "Escape closes the filters and nothing else.");

    session.OpenFilters();
    session.CloseFilters();
    LiveSession.Expect(!filters.IsOpen, "The Filters button closes the filters.");
  }

  private static async Task DocumentAsync(LiveSession session, CancellationToken ct)
  {
    await session.OpenUploadAsync(ct);
    DocumentViewModel document = session.ActiveDocument;
    await session.WaitForAsync(() => document.Inspector.Details is not null && document.Thumbnails.All(t => t.Image is not null), "the bundle's facts and thumbnails", ct);
    Control page = session.Find<Control>("PageArea");
    LiveSession.Expect(document.PagesPanel.IsDocked && !document.DetailsPanel.IsOpen, "A document opens with Pages docked and Details closed.");
    double besidePages = page.Bounds.Width;
    session.SaveScreenshot("panels-pages-docked");

    session.Click(session.Find<Button>("PagesPinButton"));
    Rect area = page.Bounds;
    LiveSession.Expect(document.PagesPanel.IsFlyout && area.Width > besidePages, "Unpinned, Sheets lies over the sheet, which is wider.");
    session.SaveScreenshot("panels-pages-flyout");

    session.Click(session.Find<ToggleButton>("DetailsPanelButton"));
    LiveSession.Expect(document.DetailsPanel.IsFlyout && !document.PagesPanel.IsOpen, "Opening Details over the sheet closes Sheets.");
    LiveSession.Expect(page.Bounds == area, $"The sheet keeps its place and size ({area}, now {page.Bounds}).");
    session.SaveScreenshot("panels-details-flyout");

    session.PressKey(Key.Escape, PhysicalKey.Escape);
    LiveSession.Expect(!document.DetailsPanel.IsOpen && ReferenceEquals(session.ViewModel.Documents.ActiveDocument, document), "Escape closes Details and stays in the bundle.");

    session.Click(session.Find<ToggleButton>("DetailsPanelButton"));
    session.Click(session.Find<TextBlock>("PageCountText"));
    LiveSession.Expect(!document.DetailsPanel.IsOpen, "A click elsewhere closes Details.");

    session.Click(session.Find<ToggleButton>("DetailsPanelButton"));
    session.Click(session.Find<Button>("DetailsPinButton"));
    LiveSession.Expect(document.DetailsPanel.IsDocked && page.Bounds.Width < area.Width, "The pin docks Details beside the sheet.");
    session.SaveScreenshot("panels-details-docked");
  }

  private static bool Same(double a, double b) => Math.Abs(a - b) < 0.5;
}