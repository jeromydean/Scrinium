using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.Planned;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-28: the concept's planned parts are on screen, disabled, with their catalog tooltip and name, in
/// every area (rail, top bar, status bar, filter panel, results header, selection bar, preview, viewer, Preferences). A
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
    ExpectPlanned(session.Find<Control>("RailHome"), PlannedFeatures.Home);
    ExpectPlanned(session.Find<Control>("SearchScopeButton"), PlannedFeatures.SearchScope);
    ExpectPlanned(session.Find<Control>("NotificationsButton"), PlannedFeatures.Notifications);
    session.OpenFilters();
    ExpectPlanned(session.Find<Control>("PlannedSavedSearches"), PlannedFeatures.SavedSearches);
    // PREF-1 moved Settings' Personal entries to the Preferences screen, which every user reaches from the rail.
    session.Click(session.Find<Button>("RailPreferences"));
    ExpectPlanned(session.Find<Control>("PreferencesNotificationsRow"), PlannedFeatures.PreferencesNotifications);
    ExpectPlanned(session.Find<Control>("PreferencesSavedSearchesRow"), PlannedFeatures.PreferencesSavedSearches);
    session.ViewModel.ShowSearchCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();

    await session.SearchForUploadAsync(ct);
    ExpectPlanned(session.Find<Control>("SaveSearchButton"), PlannedFeatures.SaveSearch);
    Control row = session.Find<ListBox>("ResultsList").ContainerFromIndex(0)
      ?? throw new LiveCheckFailedException("The result row is not shown.");
    // UI-26 (POC-5) shipped the row check box: ticking it shows the selection bar, whose Access and Merge are planned.
    CheckBox selectBox = row.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "ResultSelectBox");
    session.Click(selectBox);
    await session.WaitForAsync(() => session.ViewModel.Search.HasSelection, "the selection bar to show", ct);
    ExpectPlanned(session.Find<Control>("BulkAccessButton"), PlannedFeatures.BulkAccess);
    ExpectPlanned(session.Find<Control>("BulkMergeButton"), PlannedFeatures.BulkMerge);
    session.Click(session.Find<Button>("ClearSelectionButton"));
    await session.WaitForAsync(() => !session.ViewModel.Search.HasSelection, "the selection to clear", ct);

    // A click elsewhere on the row selects it and opens the preview.
    session.Click(row.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "ResultTitle"));
    await session.WaitForAsync(() => session.ViewModel.Search.Preview.IsOpen && !session.ViewModel.Search.Preview.IsLoading, "the preview to open", ct);
    // UI-14 shipped the preview's Details tab, UI-19 Open beside and New window: no longer planned.
    LiveSession.Expect(session.Find<Button>("PreviewTabDetails").IsEffectivelyEnabled, "The Details tab is enabled.");
    // SEARCH-19 shipped the Similar tab, HELP-1 the Help menu: no longer planned.
    LiveSession.Expect(session.Find<Button>("PreviewTabSimilar").IsEffectivelyEnabled, "The Similar tab is enabled.");
    LiveSession.Expect(session.Find<Button>("HelpButton").IsEffectivelyEnabled, "The Help button is enabled.");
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
    // UI-14: the details toggle opens the inspector, whose link button, later tabs and Correspondent row are planned (POC-5 enabled the edit button).
    ToggleButton details = session.Find<ToggleButton>("DetailsPanelButton");
    LiveSession.Expect(details.IsEffectivelyEnabled, "The details toggle is enabled.");
    session.Click(details);
    await session.WaitForAsync(() => session.Find<Control>("Inspector").IsEffectivelyVisible, "the inspector to open", ct);
    ExpectPlanned(session.Find<Control>("InspectorLinkButton"), PlannedFeatures.LinkToRecord);
    ExpectPlanned(session.Find<Control>("InspectorTabVersions"), PlannedFeatures.VersionsTab);
    ExpectPlanned(session.Find<Control>("InspectorTabNotes"), PlannedFeatures.NotesTab);
    ExpectPlanned(session.Find<Control>("InspectorTabHistory"), PlannedFeatures.HistoryTab);
    session.SaveScreenshot("planned-viewer-light");
    session.Click(details);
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