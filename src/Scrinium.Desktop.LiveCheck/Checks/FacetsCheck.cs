using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LiveChartsCore.Drawing;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.SkiaSharpView.Avalonia;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// POC-6: the filter panel's counts against the running stack. A second window signed in as the dev admin (a Records
/// manager) creates a fresh tag and document type and uploads two documents, both with the tag and one with the type. With
/// the tag ticked, so only the run's two documents count: the type counts 1 and "No type" 1; ticking the type keeps "No
/// type" at 1 and narrows the tag to 1; "Me" under Uploaded by counts both; today's histogram bar (the PC's time zone)
/// exists, and a real click on it sets "Uploaded: today – today" and still finds both. Screenshots of the panel in light
/// and dark. The run's tag and type are archived at the end.
/// </summary>
public sealed class FacetsCheck : ILiveCheck
{
  public string Name => "facets";

  public string Description => "Filter panel counts, Uploaded by Me and a click on today's uploads histogram bar, for two fresh uploads";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveWitness witness = session.Witness
      ?? throw new LiveCheckFailedException($"No second user: run docker/ui-live-check.ps1, which sets {LiveCheckOptions.WitnessTokenVariable}.");

    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string tagName = "live-facets-" + runId[..12];
    string typeName = "Live facets " + runId[..12];
    List<(MetadataListKind Kind, Guid Id)> created = [];

    MainWindowViewModel adminViewModel = witness.ViewModel;
    MainWindow adminWindow = new() { DataContext = adminViewModel, Width = 1440, Height = 900 };
    // WebView2 can't run headless (as in the main window).
    adminWindow.PageWebViewFactory = () => null;
    adminWindow.Show();
    try
    {
      await adminViewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();
      LiveSession.Expect(adminViewModel.IsSignedIn, "The admin window signed in: " + adminViewModel.SignInError);
      LiveSession admin = session.For(adminWindow, adminViewModel, witness.ApiClient, session.Upload);
      await admin.WaitForAsync(() => adminViewModel.CanManageMetadata, "the admin's profile with metadata.manage (the Records manager role)", ct);

      admin.Note("Step: a tag, a type and two uploads.");
      AdminListEntry tag = await witness.ApiClient.CreateAdminListEntryAsync(MetadataListKind.Tags, new ListEntryChange(tagName, TagPalette.All[0].Name, null), ct);
      created.Add((MetadataListKind.Tags, tag.Id));
      AdminListEntry type = await witness.ApiClient.CreateAdminListEntryAsync(MetadataListKind.DocumentTypes, new ListEntryChange(typeName, null, null), ct);
      created.Add((MetadataListKind.DocumentTypes, type.Id));
      string[] runIds = [runId[..16] + "a", runId[..16] + "b"];
      LiveUpload typed = await LiveUpload.CreateAsync(witness.ApiClient, runIds[0], LiveUpload.FileNameFor(runIds[0]), LiveUpload.SyntheticPdf(runIds[0]), "application/pdf", new UploadChoice(type.Id, [tag.Id]), admin.Clock, ct);
      LiveUpload untyped = await LiveUpload.CreateAsync(witness.ApiClient, runIds[1], LiveUpload.FileNameFor(runIds[1]), LiveUpload.SyntheticPdf(runIds[1]), "application/pdf", new UploadChoice(null, [tag.Id]), admin.Clock, ct);
      admin.Note($"Uploaded documents {typed.DocumentNumber} (type and tag) and {untyped.DocumentNumber} (tag).");

      admin.Note("Step: counts with the tag ticked.");
      await CountsAsync(admin, tagName, typeName, ct);
      admin.Note("Step: Uploaded by Me.");
      await UploadedByMeAsync(admin, ct);
      admin.Note("Step: today's histogram bar.");
      await TodaysBarAsync(admin, [typed, untyped], ct);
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

      adminWindow.Close();
    }
  }

  // A blank search, the run's tag ticked: the type counts 1 and "No type" 1. Ticking the type keeps "No type" (its own
  // filter is left out of its counts) and narrows the tag to 1.
  private static async Task CountsAsync(LiveSession admin, string tagName, string typeName, CancellationToken ct)
  {
    SearchViewModel search = admin.ViewModel.Search;
    SearchFiltersViewModel filters = search.Filters;
    // The lists were loaded at sign-in, before the run's tag and type existed.
    await search.Lists.LoadAsync(ct);
    admin.Reset();
    admin.ViewModel.Documents.ActivateSearch();
    TextBox box = admin.Find<TextBox>("SearchBox");
    admin.Click(box);
    box.Clear();
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    await WaitForCountsAsync(admin, () => true, "the blank search's counts", ct);
    admin.OpenFilters();
    ShowAllTypes(admin, "DocumentTypesShowAllButton", filters.HasMoreDocumentTypes, () => filters.DocumentTypeOptions.Count);
    LiveSession.Expect(filters.DocumentTypeOptions.Any(o => o.Name == typeName), "The run's type is listed under Show all.");

    if (!filters.TagOptions.Any(o => o.Name == tagName))
    {
      admin.Note("The run's tag isn't in the top 10: Show all.");
      Button showAll = admin.Find<Button>("TagsShowAllButton");
      showAll.BringIntoView();
      admin.Click(showAll);
      await WaitForCountsAsync(admin, () => filters.TagOptions.Any(o => o.Name == tagName), "the run's tag under Show all", ct);
    }

    ToggleButton tagToggle = TagToggle(admin, tagName);
    tagToggle.BringIntoView();
    admin.Click(tagToggle);
    await WaitForCountsAsync(admin, () => search.Results.Count == 2 && TypeCount(filters, typeName) == 1, "the run's two documents with the tag ticked", ct);
    LiveSession.Expect(TypeCount(filters, typeName) == 1, $"The run's type counts 1 ({TypeCount(filters, typeName)}).");
    LiveSession.Expect(TypeCount(filters, SearchFiltersViewModel.NoTypeName) == 1, $"\"No type\" counts 1 ({TypeCount(filters, SearchFiltersViewModel.NoTypeName)}).");
    LiveSession.Expect(TagCount(filters, tagName) == 2, $"The ticked tag counts 2 ({TagCount(filters, tagName)}).");
    SaveLightAndDark(admin, "facets-panel");

    // UI-41: "Show less" keeps the types with documents. (The run's type and "No type" count 1 each.)
    Button lessTypes = admin.Find<Button>("DocumentTypesShowAllButton");
    if (filters.HasMoreDocumentTypes)
    {
      lessTypes.BringIntoView();
      admin.Click(lessTypes);
    }

    // UI-46: the run's two PDFs count under their group, and no other group has documents.
    string groups = string.Join(", ", filters.FileTypeGroups.Select(g => g.Label + " " + g.CountText));
    LiveSession.Expect(filters.FileTypeGroups.All(g => g.Count == (g.Label == "PDF" ? 2 : 0)), $"PDF counts 2 and the other file type groups 0 ({groups}).");
    LiveSession.Expect(TypeCount(filters, typeName) == 1, "The short Document type list keeps the run's type.");
    SaveLightAndDark(admin, "facets-panel-short");

    CheckBox typeBox = TypeCheckBox(admin, typeName);
    typeBox.BringIntoView();
    admin.Click(typeBox);
    await WaitForCountsAsync(admin, () => search.Results.Count == 1 && TagCount(filters, tagName) == 1, "the type's document with the counts narrowed", ct);
    LiveSession.Expect(TypeCount(filters, SearchFiltersViewModel.NoTypeName) == 1, $"Ticking the type keeps \"No type\" at 1 ({TypeCount(filters, SearchFiltersViewModel.NoTypeName)}).");
    LiveSession.Expect(TagCount(filters, tagName) == 1, $"Ticking the type narrows the tag to 1 ({TagCount(filters, tagName)}).");
    admin.SaveScreenshot("facets-type-ticked");

    typeBox = TypeCheckBox(admin, typeName);
    typeBox.BringIntoView();
    admin.Click(typeBox);
    await WaitForCountsAsync(admin, () => search.Results.Count == 2, "both documents again", ct);
  }

  // "Me" (the admin uploaded both) counts both, and ticking it still finds both.
  private static async Task UploadedByMeAsync(LiveSession admin, CancellationToken ct)
  {
    SearchViewModel search = admin.ViewModel.Search;
    UploaderFilterOption me = search.Filters.UploaderOptions.FirstOrDefault(o => o.IsMe)
      ?? throw new LiveCheckFailedException("Uploaded by has no \"Me\".");
    LiveSession.Expect(search.Filters.UploaderOptions[0].IsMe, "\"Me\" is listed first under Uploaded by.");
    LiveSession.Expect(me.Count == 2, $"\"Me\" counts both uploads ({me.Count}).");

    Dispatcher.UIThread.RunJobs();
    CheckBox box = admin.Find<ItemsControl>("FilterUploaders").GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(c => Equals(c.Content, UploaderFilterOption.MeLabel))
      ?? throw new LiveCheckFailedException("The panel shows no \"Me\" check box.");
    box.BringIntoView();
    admin.Click(box);
    await WaitForCountsAsync(admin, () => search.QuickFilters.UploadedBy.HasSelection && search.Results.Count == 2, "Uploaded by Me to keep both documents", ct);
    LiveSession.Expect(search.QuickFilters.UploadedBy.Text == "Uploaded by: Me", "The quick filter button says \"Uploaded by: Me\".");
    admin.SaveScreenshot("facets-uploaded-by-me");
  }

  // Today's bar, the PC's time zone, holds both; a real click on it sets the Uploaded range to today and finds both.
  private static async Task TodaysBarAsync(LiveSession admin, IReadOnlyList<LiveUpload> uploads, CancellationToken ct)
  {
    SearchViewModel search = admin.ViewModel.Search;
    SearchFiltersViewModel filters = search.Filters;
    DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(admin.UtcNow, admin.Clock.LocalTimeZone).DateTime);
    IReadOnlyList<UploadHistogramBar> bars = filters.UploadBars;
    int index = HistogramPoints.IndexOf(bars, today);
    LiveSession.Expect(index >= 0, $"The histogram has a bar for today, {today:d MMM yyyy} ({UploadHistogramBar.Describe(bars)}).");
    LiveSession.Expect(bars[index].Count == 2, $"Today's bar holds both uploads ({bars[index].Count}).");

    UploadHistogram histogram = admin.Find<UploadHistogram>("UploadHistogram");
    histogram.BringIntoView();
    // LiveCharts draws a moment after the layout, on its own timer; until then a click meets no column.
    CartesianChart chart = histogram.GetVisualDescendants().OfType<CartesianChart>().Single();
    Point column = HistogramPoints.ColumnPoint(histogram.Bounds.Size, index, bars.Count);
    await admin.WaitForAsync(
      () =>
      {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        return chart.GetPointsAt(new LvcPointD(column.X, column.Y)).Any(p => p.Index == index);
      },
      "today's bar to be drawn",
      ct);
    Point point = LiveSession.SettledPoint(histogram, admin.Window, () => HistogramPoints.ColumnPoint(histogram.Bounds.Size, index, bars.Count));
    admin.Window.MouseDown(point, MouseButton.Left);
    admin.Window.MouseUp(point, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();

    DateTime day = today.ToDateTime(TimeOnly.MinValue);
    string expected = "Uploaded: " + SearchFilterChips.DescribeRange(day, day);
    await WaitForCountsAsync(admin, () => search.QuickFilters.Date.Text == expected, $"the quick filter button \"{expected}\"", ct);
    LiveSession.Expect(search.Results.Count == 2 && uploads.All(u => search.Results.Any(r => r.BundleId == u.BundleId)), $"Today's local filter finds both uploads ({search.Results.Count} results).");
    admin.SaveScreenshot("facets-histogram-today");
  }

  // UI-41: a real click on "Show all" lists more types.
  private static void ShowAllTypes(LiveSession admin, string button, bool hasMore, Func<int> count)
  {
    if (!hasMore)
    {
      admin.Note(button + " isn't offered: every type is listed already.");
      return;
    }

    Button link = admin.Find<Button>(button);
    if (Equals(link.Content, "Show less"))
    {
      // An earlier check in this window opened the list.
      link.BringIntoView();
      admin.Click(link);
    }

    int few = count();
    link.BringIntoView();
    admin.Click(link);
    LiveSession.Expect(count() > few && Equals(link.Content, "Show less"), $"{button} lists more types ({few} before, {count()} after).");
  }

  // Waits for the search and its counts to answer and the condition to hold.
  private static async Task WaitForCountsAsync(LiveSession admin, Func<bool> condition, string what, CancellationToken ct)
  {
    SearchViewModel search = admin.ViewModel.Search;
    await admin.WaitForAsync(
      () => !search.IsSearching && search.PendingFacets.IsCompleted && (search.HasFacets || search.HasFacetsError) && condition(),
      what + (search.HasFacetsError ? " (counts unavailable: " + search.FacetsError + ")" : string.Empty),
      ct);
    LiveSession.Expect(!search.HasFacetsError, "The counts answered: " + search.FacetsError);
  }

  private static long? TypeCount(SearchFiltersViewModel filters, string name) => filters.DocumentTypeOptions.FirstOrDefault(o => o.Name == name)?.Count;

  private static long? TagCount(SearchFiltersViewModel filters, string name) => filters.TagOptions.FirstOrDefault(o => o.Name == name)?.Count;

  private static CheckBox TypeCheckBox(LiveSession session, string label)
  {
    Dispatcher.UIThread.RunJobs();
    return session.Find<ItemsControl>("FilterDocumentTypes").GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(c => Equals(c.Content, label))
      ?? throw new LiveCheckFailedException($"The type filter has no '{label}' entry.");
  }

  private static ToggleButton TagToggle(LiveSession session, string name)
  {
    Dispatcher.UIThread.RunJobs();
    return session.Find<ItemsControl>("FilterTags").GetVisualDescendants().OfType<ToggleButton>()
      .FirstOrDefault(t => t.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text == name))
      ?? throw new LiveCheckFailedException($"The tag filter has no '{name}' chip.");
  }

  private static void SaveLightAndDark(LiveSession admin, string name)
  {
    ThemeVariant? requested = admin.Window.RequestedThemeVariant;
    try
    {
      foreach ((ThemeVariant variant, string suffix) in new[] { (ThemeVariant.Light, "-light"), (ThemeVariant.Dark, "-dark") })
      {
        admin.Window.RequestedThemeVariant = variant;
        Dispatcher.UIThread.RunJobs();
        admin.SaveScreenshot(name + suffix);
      }
    }
    finally
    {
      admin.Window.RequestedThemeVariant = requested;
      Dispatcher.UIThread.RunJobs();
    }
  }
}