using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.Planned;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-28: the concept's planned parts are on screen, disabled, with their catalog tooltip and name, in
/// every area (rail, top bar, status bar, filter panel, results header and rows, preview, viewer). A
/// real hover opens a disabled part's tooltip. Saves the search screen in both themes and the viewer,
/// to compare with design/ui-revamp/02-search-*.png and 03-document-tabs-light.png.
/// </summary>
public sealed class PlannedCheck : ILiveCheck
{
  public string Name => "planned";

  public string Description => "planned parts disabled with their PLAN tooltip in every area, a hover opens one; planned-search light/dark and planned-viewer screenshots";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    // The results header shows its planned tools only when the uploads pane leaves it room (UI-27).
    session.ViewModel.Upload.IsPaneOpen = false;
    Dispatcher.UIThread.RunJobs();

    ExpectPlanned(session.Find<Control>("RailHome"), PlannedFeatures.Home);
    ExpectPlanned(session.Find<Control>("SearchScopeButton"), PlannedFeatures.SearchScope);
    ExpectPlanned(session.Find<Control>("NotificationsButton"), PlannedFeatures.Notifications);
    ExpectPlanned(session.Find<Control>("IndexStatusPanel"), PlannedFeatures.IndexStatus);
    ExpectPlanned(session.Find<Control>("PlannedSavedSearches"), PlannedFeatures.SavedSearches);

    await session.SearchForUploadAsync(ct);
    ExpectPlanned(session.Find<Control>("SaveSearchButton"), PlannedFeatures.SaveSearch);
    ExpectPlanned(session.Find<Control>("TableViewButton"), PlannedFeatures.TableView);
    Control row = session.Find<ListBox>("ResultsList").ContainerFromIndex(0)
      ?? throw new LiveCheckFailedException("The result row is not shown.");
    CheckBox selectBox = row.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "ResultSelectBox");
    ExpectPlanned(selectBox, PlannedFeatures.SelectResult);

    // A click on the planned check box selects the row and opens the preview, like a click elsewhere.
    session.Click(selectBox);
    await session.WaitForAsync(() => session.ViewModel.Search.Preview.IsOpen && !session.ViewModel.Search.Preview.IsLoading, "the preview to open", ct);
    LiveSession.Expect(selectBox.IsChecked != true, "The planned check box stays unticked.");
    ExpectPlanned(session.Find<Control>("PreviewTabDetails"), PlannedFeatures.DetailsTab);
    // UI-19 shipped Open beside and New window: no longer planned.
    LiveSession.Expect(session.Find<Button>("PreviewOpenBesideButton").IsEffectivelyEnabled, "Open beside is enabled.");
    LiveSession.Expect(session.Find<Button>("PreviewNewWindowButton").IsEffectivelyEnabled, "New window is enabled.");

    // A real hover opens a disabled part's tooltip (ToolTip.ShowOnDisabled).
    Button saveSearch = session.Find<Button>("SaveSearchButton");
    session.Hover(saveSearch);
    await session.WaitForAsync(() => ToolTip.GetIsOpen(saveSearch), "the tooltip of the disabled Save this search button to open", ct);
    session.Note("Tooltip: " + ToolTip.GetTip(saveSearch));

    session.Window.RequestedThemeVariant = ThemeVariant.Light;
    session.SaveScreenshot("planned-search-light");
    session.Window.RequestedThemeVariant = ThemeVariant.Dark;
    session.SaveScreenshot("planned-search-dark");
    session.Window.RequestedThemeVariant = null;
    ToolTip.SetIsOpen(saveSearch, false);

    await session.OpenUploadAsync(ct);
    ExpectPlanned(session.Find<Control>("DownloadButton"), PlannedFeatures.Download);
    ExpectPlanned(session.Find<Control>("DetailsPanelButton"), PlannedFeatures.DetailsPanel);
    session.SaveScreenshot("planned-viewer-light");
  }

  private static void ExpectPlanned(Control part, PlannedFeature feature)
  {
    string name = part.Name ?? part.GetType().Name;
    LiveSession.Expect(part.IsEffectivelyVisible, $"{name} is shown.");
    LiveSession.Expect(!part.IsEffectivelyEnabled, $"{name} is disabled.");
    LiveSession.Expect(Equals(ToolTip.GetTip(part), feature.ToolTip) && ToolTip.GetShowOnDisabled(part), $"{name} has the tooltip for {feature.Name} ({feature.PlanIdText}), shown while disabled.");
    LiveSession.Expect(AutomationProperties.GetName(part) == feature.AccessibleName, $"{name} is named '{feature.AccessibleName}'.");
  }
}