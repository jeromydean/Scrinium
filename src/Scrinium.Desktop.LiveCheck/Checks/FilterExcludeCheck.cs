using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// SEARCH-23: leaving values out, All / Any for tags and "No tags" against the running stack. A second window signed in as the
/// dev admin (a Records manager) makes a type and two tags, A and B, and uploads three documents of the type: with A and B, with A, and
/// without tags. The type is picked first, so other documents don't count. Then it picks both tags under All and Any, leaves B out with
/// its button, picks "No tags", leaves it out with the minus key, and leaves B out from a result's menu. After each step the
/// results and the counts must agree. The run's type and tags are archived at the end.
/// </summary>
public sealed class FilterExcludeCheck : ILiveCheck
{
  public string Name => "filter-exclude";

  public string Description => "Leave out by button, minus key and a result's menu, All / Any for tags, \"No tags\"; filter-exclude-* screenshots";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveWitness witness = session.Witness
      ?? throw new LiveCheckFailedException($"No second user: run docker/ui-live-check.ps1, which sets {LiveCheckOptions.WitnessTokenVariable}.");
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string suffix = " " + runId[..8];
    List<(MetadataListKind Kind, Guid Id)> created = [];

    MainWindowViewModel viewModel = witness.ViewModel;
    MainWindow window = new() { DataContext = viewModel, Width = 1440, Height = 900 };
    // WebView2 can't run headless (as in the main window).
    window.PageWebViewFactory = () => null;
    window.Show();
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();
      LiveSession.Expect(viewModel.IsSignedIn, "The admin window signed in: " + viewModel.SignInError);
      LiveSession admin = session.For(window, viewModel, witness.ApiClient, session.Upload);
      await admin.WaitForAsync(() => viewModel.CanManageMetadata, "the admin's profile with metadata.manage (the Records manager role)", ct);

      admin.Note("Step: a type, two tags and three uploads.");
      string typeName = "Live exclude" + suffix;
      string a = "live-a" + suffix;
      string b = "live-b" + suffix;
      Guid type = await CreateAsync(witness, created, MetadataListKind.DocumentTypes, new ListEntryChange(typeName, null, null), ct);
      Guid tagA = await CreateAsync(witness, created, MetadataListKind.Tags, new ListEntryChange(a, TagPalette.All[0].Name, null), ct);
      Guid tagB = await CreateAsync(witness, created, MetadataListKind.Tags, new ListEntryChange(b, TagPalette.All[1].Name, null), ct);
      LiveUpload both = await UploadAsync(admin, witness, runId[..15] + "a", type, [tagA, tagB], ct);
      LiveUpload onlyA = await UploadAsync(admin, witness, runId[..15] + "b", type, [tagA], ct);
      LiveUpload untagged = await UploadAsync(admin, witness, runId[..15] + "c", type, [], ct);

      await PickTypeAsync(admin, typeName, ct);
      await StepsAsync(admin, a, b, both, onlyA, untagged, ct);
    }
    finally
    {
      // Repeated runs mustn't fill the pickers.
      foreach ((MetadataListKind kind, Guid id) in created)
      {
        try
        {
          await witness.ApiClient.ArchiveAdminListEntryAsync(kind, id, ct);
        }
        catch (ScriniumApiException ex)
        {
          session.Note($"Couldn't archive {kind} {id}: {ex.Message}");
        }
      }

      window.Close();
    }
  }

  // A blank search with only the run's type, so the steps count only the run's documents.
  private static async Task PickTypeAsync(LiveSession admin, string typeName, CancellationToken ct)
  {
    SearchViewModel search = admin.ViewModel.Search;
    // The lists were loaded at sign-in, before the run's type and tags existed.
    await search.Lists.LoadAsync(ct);
    admin.Reset();
    admin.ViewModel.Documents.ActivateSearch();
    TextBox box = admin.Find<TextBox>("SearchBox");
    admin.Click(box);
    box.Clear();
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    await AppliedAsync(admin, ct);
    Border types = OpenList(admin, "QuickTypeFilter");
    if (!search.Filters.DocumentTypeOptions.Any(o => o.Name == typeName))
    {
      LiveSession.ClickInPopup(types.GetVisualDescendants().OfType<Button>().Single(c => c.Name == "DocumentTypesShowAllButton"));
    }

    LiveSession.ClickInPopup(BoxOf(Option(types, typeName)));
    await AppliedAsync(admin, ct);
    LiveSession.Expect(search.Results.Count == 3, $"The run's type finds its three documents ({search.Results.Count}).");
  }

  private static async Task StepsAsync(LiveSession admin, string a, string b, LiveUpload both, LiveUpload onlyA, LiveUpload untagged, CancellationToken ct)
  {
    admin.Note("Step: tags A and B under All, then Any.");
    Border list = OpenList(admin, "QuickTagsFilter");
    LiveSession.ClickInPopup(BoxOf(Option(list, a)));
    await ExpectAsync(admin, "A picked", [both, onlyA], (a, 2), (b, 1), 1, ct);
    LiveSession.ClickInPopup(BoxOf(Option(list, b)));
    await ExpectAsync(admin, "A and B picked under All", [both], (a, 1), (b, 1), 1, ct);
    LiveSession.ClickInPopup(list.GetVisualDescendants().OfType<RadioButton>().Single(r => r.Name == "TagModeAny"));
    await ExpectAsync(admin, "A and B picked under Any", [both, onlyA], (a, 2), (b, 1), 1, ct);

    admin.Note("Step: B left out with its button.");
    FilterOptionControl chip = Option(list, b);
    Hover(chip);
    Button leaveOut = chip.GetVisualDescendants().OfType<Button>().Single(c => c.Name == "LeaveOutButton");
    LiveSession.Expect(leaveOut.IsEffectivelyVisible, "The chip under the pointer shows its \"Leave out\" button.");
    SaveLightAndDark(admin, "filter-exclude-hover");
    LiveSession.ClickInPopup(leaveOut);
    await ExpectAsync(admin, "A picked and B left out", [onlyA], (a, 1), (b, null), 1, ct);
    SaveLightAndDark(admin, "filter-exclude-left-out");

    admin.Note("Step: \"No tags\" picked, then left out with the minus key.");
    list = await ClearTagsAsync(admin, ct);
    LiveSession.ClickInPopup(BoxOf(Option(list, SearchFiltersViewModel.NoTagsName)));
    await ExpectAsync(admin, "\"No tags\" picked", [untagged], null, null, 1, ct);
    list = await ClearTagsAsync(admin, ct);
    FilterOptionControl noTags = Option(list, SearchFiltersViewModel.NoTagsName);
    BoxOf(noTags).Focus(NavigationMethod.Tab);
    TopLevel popup = TopLevel.GetTopLevel(noTags) ?? throw new LiveCheckFailedException("The list isn't shown.");
    popup.KeyPressQwerty(PhysicalKey.Minus, RawInputModifiers.None);
    popup.KeyReleaseQwerty(PhysicalKey.Minus, RawInputModifiers.None);
    await ExpectAsync(admin, "\"No tags\" left out", [both, onlyA], (a, 2), (b, 1), null, ct);
    LiveSession.Expect(admin.ViewModel.Search.QuickFilters.Tags.Text == "Tags: has a tag", $"The button reads \"Tags: has a tag\" ({admin.ViewModel.Search.QuickFilters.Tags.Text}).");
    SaveLightAndDark(admin, "filter-exclude-no-tags");

    admin.Note("Step: B left out from a result's menu.");
    list = await ClearTagsAsync(admin, ct);
    CloseList(admin, list);
    await LeaveOutFromResultAsync(admin, b, both, ct);
    await ExpectAsync(admin, "B left out from a result", [onlyA, untagged], (a, 1), (b, null), 1, ct);
    LiveSession.Expect(admin.ViewModel.Search.SelectedResult is null && admin.ViewModel.Documents.Documents.Count == 0, "The menu neither selected nor opened the row.");
    admin.SaveScreenshot("filter-exclude-from-result");
  }

  private static async Task LeaveOutFromResultAsync(LiveSession admin, string tag, LiveUpload upload, CancellationToken ct)
  {
    SearchViewModel search = admin.ViewModel.Search;
    await admin.WaitForAsync(() => search.Results.Count == 3, "all three documents again", ct);
    int index = search.Results.ToList().FindIndex(r => r.BundleId == upload.BundleId);
    Control row = admin.Find<ListBox>("ResultsList").ContainerFromIndex(index) ?? throw new LiveCheckFailedException("The result row is not shown.");
    Button value = row.GetVisualDescendants().OfType<Button>().FirstOrDefault(c => c.Name == "ResultTagChip" && c.DataContext is TagChipItem item && item.Name == tag)
      ?? throw new LiveCheckFailedException("The row has no chip for tag B.");
    List<MenuItem> items = [];
    using (Control.LoadedEvent.AddClassHandler<MenuItem>((item, _) => items.Add(item)))
    {
      Point centre = LiveSession.SettledPoint(value, admin.Window);
      admin.Window.MouseDown(centre, MouseButton.Right);
      admin.Window.MouseUp(centre, MouseButton.Right);
      Dispatcher.UIThread.RunJobs();
    }

    MenuItem leaveOut = items.SingleOrDefault(i => i.Name == "FilterLinkLeaveOut") ?? throw new LiveCheckFailedException("A right-click on the tag opens no menu.");
    admin.SaveScreenshot("filter-exclude-menu");
    LiveSession.ClickInPopup(leaveOut);
  }

  // The results are exactly these documents, and the counts beside the options are these (null: no count, or not listed).
  private static async Task ExpectAsync(LiveSession admin, string step, LiveUpload[] documents, (string Name, long? Count)? a, (string Name, long? Count)? b, long? noTags, CancellationToken ct)
  {
    await AppliedAsync(admin, ct);
    SearchViewModel search = admin.ViewModel.Search;
    HashSet<Guid> found = [.. search.Results.Select(r => r.BundleId)];
    LiveSession.Expect(found.SetEquals(documents.Select(d => d.BundleId)), $"{step}: {documents.Length} results ({search.Results.Count}).");
    foreach ((string name, long? count) in new[] { a, b }.OfType<(string, long?)>())
    {
      long? shown = search.Filters.TagOptions.FirstOrDefault(o => o.Name == name)?.Count;
      LiveSession.Expect(shown == count, $"{step}: {name} counts {count?.ToString(CultureInfo.InvariantCulture) ?? "nothing"} ({shown}).");
    }

    long? untagged = search.Filters.NoTags.Count;
    LiveSession.Expect(untagged == noTags, $"{step}: No tags counts {noTags?.ToString(CultureInfo.InvariantCulture) ?? "nothing"} ({untagged}).");
  }

  // The × of the Tags button; its list is opened again.
  private static async Task<Border> ClearTagsAsync(LiveSession admin, CancellationToken ct)
  {
    QuickFilterButton button = admin.Find<QuickFilterButton>("QuickTagsFilter");
    admin.Click(button.GetVisualDescendants().OfType<Button>().Single(c => c.Name == "ClearButton"));
    await AppliedAsync(admin, ct);
    LiveSession.Expect(!admin.ViewModel.Search.QuickFilters.Tags.HasSelection, "The × clears picked and left-out tags together.");
    Border list = ListOf(button);
    return list.IsEffectivelyVisible && TopLevel.GetTopLevel(list) is not null ? list : OpenList(admin, "QuickTagsFilter");
  }

  private static async Task<Guid> CreateAsync(LiveWitness witness, List<(MetadataListKind Kind, Guid Id)> created, MetadataListKind kind, ListEntryChange change, CancellationToken ct)
  {
    AdminListEntry entry = await witness.ApiClient.CreateAdminListEntryAsync(kind, change, ct);
    created.Add((kind, entry.Id));
    return entry.Id;
  }

  private static Task<LiveUpload> UploadAsync(LiveSession session, LiveWitness witness, string runId, Guid type, Guid[] tags, CancellationToken ct) =>
    LiveUpload.CreateAsync(witness.ApiClient, runId, LiveUpload.FileNameFor(runId), LiveUpload.SyntheticPdf(runId), "application/pdf", new UploadChoice(type, tags), session.Clock, ct);

  private static Border OpenList(LiveSession session, string name)
  {
    Dispatcher.UIThread.RunJobs();
    QuickFilterButton button = session.Find<QuickFilterButton>(name);
    session.Click(button.GetVisualDescendants().OfType<ToggleButton>().Single(c => c.Name == "OpenButton"));
    Border list = ListOf(button);
    LiveSession.Expect(list.IsEffectivelyVisible && TopLevel.GetTopLevel(list) is not null, $"{name} opens its list.");
    return list;
  }

  private static Border ListOf(QuickFilterButton button) =>
    button.GetLogicalDescendants().OfType<Popup>().Single(p => p.Name == "ListPopup").Child as Border ?? throw new LiveCheckFailedException("The button has no list.");

  private static void CloseList(LiveSession session, Border list)
  {
    (TopLevel.GetTopLevel(list) ?? session.Window).KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
    Dispatcher.UIThread.RunJobs();
  }

  private static FilterOptionControl Option(Border list, string label)
  {
    Dispatcher.UIThread.RunJobs();
    return list.GetVisualDescendants().OfType<FilterOptionControl>().FirstOrDefault(o => o.DataContext is IFilterRow row && row.Label == label)
      ?? throw new LiveCheckFailedException($"The list has no '{label}'.");
  }

  private static ToggleButton BoxOf(FilterOptionControl option) => option.GetVisualDescendants().OfType<ToggleButton>().First();

  private static void Hover(Control control)
  {
    TopLevel top = TopLevel.GetTopLevel(control) ?? throw new LiveCheckFailedException("The option isn't shown.");
    top.MouseMove(LiveSession.SettledPoint(control, top));
    Dispatcher.UIThread.RunJobs();
  }

  private static async Task AppliedAsync(LiveSession session, CancellationToken ct)
  {
    SearchViewModel search = session.ViewModel.Search;
    await session.WaitForAsync(() => search.PendingFilterApply.IsCompleted && !search.IsSearching && search.PendingFacets.IsCompleted, "the filter change to search", ct);
    LiveSession.Expect(search.SearchError is null && !search.HasFacetsError, $"The search and its counts answered ({search.SearchError ?? search.FacetsError}).");
  }

  private static void SaveLightAndDark(LiveSession session, string name)
  {
    ThemeVariant? requested = session.Window.RequestedThemeVariant;
    foreach ((ThemeVariant variant, string suffix) in new[] { (ThemeVariant.Light, "-light"), (ThemeVariant.Dark, "-dark") })
    {
      session.Window.RequestedThemeVariant = variant;
      Dispatcher.UIThread.RunJobs();
      session.SaveScreenshot(name + suffix);
    }

    session.Window.RequestedThemeVariant = requested;
    Dispatcher.UIThread.RunJobs();
  }
}