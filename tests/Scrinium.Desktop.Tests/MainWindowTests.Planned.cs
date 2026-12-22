using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Options;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Planned;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Viewer;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// UI-28: the concept's planned parts, shown disabled with a tooltip naming their PLAN items.
public sealed partial class MainWindowTests
{
  [AvaloniaTheory]
  [InlineData("SearchScopeButton", nameof(PlannedFeatures.SearchScope))]
  [InlineData("NotificationsButton", nameof(PlannedFeatures.Notifications))]
  [InlineData("HelpButton", nameof(PlannedFeatures.Help))]
  [InlineData("IndexStatusPanel", nameof(PlannedFeatures.IndexStatus))]
  [InlineData("SessionTimerPanel", nameof(PlannedFeatures.SessionTimer))]
  [InlineData("PlannedSavedSearches", nameof(PlannedFeatures.SavedSearches))]
  [InlineData("PlannedDocumentType", nameof(PlannedFeatures.DocumentType))]
  [InlineData("PlannedUploadedBy", nameof(PlannedFeatures.UploadedBy))]
  [InlineData("PlannedTagsFilter", nameof(PlannedFeatures.TagsFilter))]
  [InlineData("MatchingPagesTag", nameof(PlannedFeatures.MatchingPages))]
  [InlineData("TableViewButton", nameof(PlannedFeatures.TableView))]
  [InlineData("GridViewButton", nameof(PlannedFeatures.GridView))]
  [InlineData("SaveSearchButton", nameof(PlannedFeatures.SaveSearch))]
  [InlineData("ExportResultsButton", nameof(PlannedFeatures.ExportResults))]
  [InlineData("PreviewOpenBesideButton", nameof(PlannedFeatures.OpenBeside))]
  [InlineData("PreviewNewWindowButton", nameof(PlannedFeatures.NewWindow))]
  [InlineData("PreviewTabHits", nameof(PlannedFeatures.HitsTab))]
  [InlineData("PreviewTabDetails", nameof(PlannedFeatures.DetailsTab))]
  [InlineData("PreviewTabSimilar", nameof(PlannedFeatures.SimilarTab))]
  public async Task PlannedPart_SignedIn_IsDisabledWithItsToolTipAndName(string name, string feature)
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(NoResults(), SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      AssertPlanned(Find<Control>(window, name), Feature(feature));
    }
    finally
    {
      window.Close();
    }
  }

  // The viewer's parts are in a document tab, so they exist only once a document is open.
  [AvaloniaTheory]
  [InlineData("ZoomOutButton", nameof(PlannedFeatures.ZoomOut))]
  [InlineData("ZoomInButton", nameof(PlannedFeatures.ZoomIn))]
  [InlineData("FitWidthButton", nameof(PlannedFeatures.FitWidth))]
  [InlineData("RotateButton", nameof(PlannedFeatures.Rotate))]
  [InlineData("FindInDocumentBox", nameof(PlannedFeatures.FindInDocument))]
  [InlineData("OcrTextLayerButton", nameof(PlannedFeatures.OcrTextLayer))]
  [InlineData("DownloadButton", nameof(PlannedFeatures.Download))]
  [InlineData("DetailsPanelButton", nameof(PlannedFeatures.DetailsPanel))]
  public async Task PlannedDocumentTabPart_DocumentOpen_IsDisabledWithItsToolTipAndName(string name, string feature)
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);

      AssertPlanned(Find<Control>(window, name), Feature(feature));
    }
    finally
    {
      window.Close();
    }
  }

  private static void AssertPlanned(Control part, PlannedFeature expected)
  {
    Assert.False(part.IsEffectivelyEnabled);
    Assert.Contains("planned", part.Classes);
    Assert.True(part.IsVisible);
    Assert.Equal(expected.ToolTip, ToolTip.GetTip(part));
    Assert.True(ToolTip.GetShowOnDisabled(part));
    Assert.Equal(expected.AccessibleName, AutomationProperties.GetName(part));
  }

  [AvaloniaTheory]
  [InlineData("PlannedSavedSearches", nameof(PlannedFeatures.SavedSearches))]
  [InlineData("PlannedDocumentType", nameof(PlannedFeatures.DocumentType))]
  [InlineData("PlannedUploadedBy", nameof(PlannedFeatures.UploadedBy))]
  [InlineData("PlannedTagsFilter", nameof(PlannedFeatures.TagsFilter))]
  public async Task PlannedSection_SignedIn_ShowsHeadingPlanTagAndDescriptionOnly(string name, string feature)
  {
    PlannedFeature expected = Feature(feature);
    (MainWindow window, MainWindowViewModel viewModel) = Show(NoResults(), SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      PlannedSection section = Find<PlannedSection>(window, name);

      Assert.True(section.IsEffectivelyVisible);
      Assert.Equal([expected.Heading, expected.PlanIdText, expected.Description], TextsIn(section));
      Assert.Empty(section.GetVisualDescendants().OfType<CheckBox>());
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void MatchingPagesTag_Always_ShowsThePlanItemAndNoNumbers()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Assert.Equal(["SEARCH-22"], TextsIn(Find<Border>(window, "MatchingPagesTag")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task PlannedParts_HidePlannedOption_AreHiddenOnlyWhenOn(bool hidePlanned)
  {
    IOptions<ScriniumClientOptions> options = Options.Create(new ScriniumClientOptions { ApiBaseUrl = new Uri("http://api.test/"), HidePlanned = hidePlanned });
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearches(apiClient, total: 1, count: 1);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), options: options);
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      Assert.Equal(!hidePlanned, Find<Control>(window, "ZoomInButton").IsVisible);
      viewModel.Documents.ActivateSearch();
      await WaitForAsync(() => viewModel.Search.Results.Count == 1 && IsShown(window, "ResultsPanel"));

      Control[] planned =
      [
        Find<Control>(window, "RailHome"),
        Find<Control>(window, "SearchScopeButton"),
        Find<Control>(window, "IndexStatusPanel"),
        Find<Control>(window, "PlannedSavedSearches"),
        Find<Control>(window, "SaveSearchButton"),
        Find<Control>(window, "PreviewTabHits"),
        RowSelectBox(window, 0),
      ];

      Assert.All(planned, part => Assert.Equal(!hidePlanned, part.IsVisible));
      Assert.True(Find<TextBox>(window, "SearchBox").IsVisible);
      Assert.True(Find<Button>(window, "RailSearch").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task RowSelectBox_Clicked_IsDisabledAndSelectsTheRowLikeAClickElsewhere()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient, FactsHit(10423, 1, "Invoice.pdf", null) with { BundleId = bundleId, SheetId = bundleId });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);
      CheckBox box = RowSelectBox(window, 0);
      Assert.False(box.IsEffectivelyEnabled);
      Assert.Equal(PlannedFeatures.SelectResult.ToolTip, ToolTip.GetTip(box));
      Assert.Equal(PlannedFeatures.SelectResult.AccessibleName, AutomationProperties.GetName(box));

      Click(window, box);
      await WaitForAsync(() => viewModel.Search.Preview.IsOpen && !viewModel.Search.Preview.IsLoading);

      Assert.NotEqual(true, box.IsChecked);
      Assert.Equal(0, Find<ListBox>(window, "ResultsList").SelectedIndex);
      Assert.Contains("selected", Find<Border>(window, "PreviewTabPreview").Classes);
      Assert.DoesNotContain("selected", Find<Border>(window, "PreviewTabHits").Classes);
      Assert.Equal("Page 1 of 2", Find<TextBlock>(window, "PreviewPageText").Text);

      window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
      window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
      await WaitForAsync(() => IsDocumentShown(viewModel));

      Assert.Equal(PdfOf(bundleId), Find<PdfPageView>(window, "PageView").Pdf);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ViewerToolbar_WithPlannedButtons_PageButtonsStillFlipPages()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, Guid childId) = AnswerViewer(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);

      Click(window, Find<Button>(window, "NextPageButton"));
      await WaitForAsync(() => IsDocumentShown(viewModel));

      Assert.Equal("Page 2 of 2", Active(viewModel).PageLabel);
      Assert.Equal(PdfOf(childId), Find<PdfPageView>(window, "PageView").Pdf);
      Assert.False(Find<Button>(window, "ZoomInButton").IsEffectivelyEnabled);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task MinimumWidth_WithPlannedParts_KeepsTodaysControlsOnScreen()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient, FactsHit(10423, 1, "Invoice.pdf", null) with { BundleId = bundleId, SheetId = bundleId });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      window.Width = 1100;
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);
      Click(window, ResultRow(window, 0));
      await WaitForAsync(() => viewModel.Search.Preview.IsOpen && !viewModel.Search.Preview.IsLoading);

      foreach (string name in TodaysControls)
      {
        Control control = Find<Control>(window, name);
        Rect bounds = control.GetTransformedBounds()?.Clip ?? default;
        Assert.True(control.IsEffectivelyVisible, $"{name} is visible.");
        Assert.True(bounds.Width >= control.Bounds.Width - 0.5 && bounds.Right <= window.Bounds.Width, $"{name} is fully on screen ({bounds}).");
      }

      Assert.True(Find<TextBox>(window, "SearchBox").Bounds.Width >= 350, "The search box keeps room to type.");
      Assert.False(Find<Button>(window, "SearchScopeButton").IsVisible, "The planned scope picker gives way in a narrow window.");
      string path = ViewCapture.SavePng(window, "search-screen-1100");
      Assert.True(new FileInfo(path).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_ViewerWithPlannedToolbar_SavesPng()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);

      string path = ViewCapture.SavePng(window, "planned-viewer-light");

      Assert.True(new FileInfo(path).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  private static readonly string[] TodaysControls =
    ["SearchBox", "FiltersButton", "UploadButton", "UploadsPaneButton", "SignOutButton", "SortBox", "PreviewOpenButton", "PreviewCloseButton"];

  private static IScriniumApiClient NoResults()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    return apiClient.Object;
  }

  private static PlannedFeature Feature(string name) =>
    typeof(PlannedFeatures).GetProperty(name)?.GetValue(null) as PlannedFeature
      ?? throw new ArgumentException($"No planned feature {name}.", nameof(name));

  private static CheckBox RowSelectBox(Window window, int index) =>
    ResultRow(window, index).GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "ResultSelectBox");
}