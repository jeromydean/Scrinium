using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Inspecting;
using Scrinium.Client.Viewing;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Viewer;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// UI-38: the filters, Pages and Details as flyouts over the content; Pages and Details also pinned beside it (UI-44).
public sealed partial class MainWindowTests
{
  [AvaloniaFact]
  public async Task FiltersFlyout_OpenedAndTwoFiltersTicked_LiesOverTheResultsAndStaysOpen()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SearchAsync(viewModel);
      ListBox results = Find<ListBox>(window, "ResultsList");
      Rect area = results.Bounds;
      double top = TopOf(window, results);
      Assert.False(IsShown(window, "FiltersPanel"), "The filters start closed.");

      Click(window, Find<ToggleButton>(window, "FiltersButton"));

      Assert.True(IsShown(window, "FiltersPanel"));
      Assert.True(viewModel.Search.Filters.Panel.IsFlyout);
      Assert.Equal(area, results.Bounds);
      Assert.Equal(top, TopOf(window, results));
      Assert.Equal(TopOf(window, Find<Control>(window, "ContentArea")), TopOf(window, Find<Control>(window, "FiltersPanel")));
      Assert.True(Find<Control>(window, "FilterPanelArea").IsKeyboardFocusWithin, "Opening the flyout moves the focus into it.");

      List<CheckBox> boxes = FileTypeBoxes(window);
      Click(window, boxes[0]);
      Click(window, boxes[1]);

      Assert.True(boxes[0].IsChecked);
      Assert.True(boxes[1].IsChecked);
      Assert.True(IsShown(window, "FiltersPanel"));
    }
    finally
    {
      window.Close();
    }
  }

  // Avalonia limits a popup without a width of its own to the main screen's width.
  [AvaloniaTheory]
  [InlineData(1100)]
  [InlineData(1920)]
  public async Task FiltersFlyout_WindowResized_ThePopupItselfIsAsWideAsTheContent(double windowWidth)
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SearchAsync(viewModel);
      Click(window, Find<ToggleButton>(window, "FiltersButton"));

      window.Width = windowWidth;
      Dispatcher.UIThread.RunJobs();

      Popup popup = window.FindControl<Popup>("FilterFlyout") ?? throw new InvalidOperationException("No popup.");
      Assert.True(popup.IsOpen);
      Assert.Equal(Find<Control>(window, "ContentArea").Bounds.Width, popup.Width);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FiltersFlyout_ResultClicked_ClosesAndSelectsThatResult()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 30, count: 30);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SearchAsync(viewModel, 30);
      Click(window, Find<ToggleButton>(window, "FiltersButton"));

      // The first row that starts below the panel.
      Control panel = Find<Control>(window, "FiltersPanel");
      double bottom = TopOf(window, panel) + panel.Bounds.Height;
      int below = Enumerable.Range(0, 30).First(i => TopOf(window, ResultRow(window, i)) >= bottom);
      ClickRightPart(window, ResultRow(window, below));

      Assert.False(viewModel.Search.Filters.Panel.IsOpen);
      Assert.False(IsShown(window, "FiltersPanel"));
      Assert.Same(viewModel.Search.Results[below], viewModel.Search.SelectedResult);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FiltersFlyout_ToggleClickedAgain_ClosesWithoutReopeningAndFocusesTheResults()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SearchAsync(viewModel);
      ToggleButton toggle = Find<ToggleButton>(window, "FiltersButton");
      Click(window, toggle);
      Click(window, toggle);

      Assert.False(viewModel.Search.Filters.Panel.IsOpen);
      Assert.False(toggle.IsChecked);
      Assert.True(Find<ListBox>(window, "ResultsList").IsKeyboardFocusWithin);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FiltersFlyout_RailSearch_OpensAndClosesIt()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SearchAsync(viewModel);

      Click(window, Find<Button>(window, "RailSearch"));
      Assert.True(IsShown(window, "FiltersPanel"));

      Click(window, Find<Button>(window, "RailSearch"));
      Assert.False(IsShown(window, "FiltersPanel"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FiltersFlyout_EscapeWithThePreviewOpen_ClosesTheFlyoutFirst()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SearchAsync(viewModel);
      ClickRightPart(window, ResultRow(window, 0));
      Assert.True(viewModel.Search.Preview.IsOpen);
      Click(window, Find<ToggleButton>(window, "FiltersButton"));

      PressKey(window, Key.Escape, PhysicalKey.Escape);

      Assert.False(viewModel.Search.Filters.Panel.IsOpen);
      Assert.True(viewModel.Search.Preview.IsOpen);
      Assert.True(Find<ListBox>(window, "ResultsList").IsKeyboardFocusWithin);

      PressKey(window, Key.Escape, PhysicalKey.Escape);
      Assert.False(viewModel.Search.Preview.IsOpen);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_FiltersFromTheTop_SavesLightAndDarkPngs()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 30, count: 30);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SearchAsync(viewModel, 30);
      Click(window, Find<ToggleButton>(window, "FiltersButton"));

      const string name = "filters-top-flyout";
      string light = ViewCapture.SavePng(window, name + "-light");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, name + "-dark");
      window.Width = 1100;
      Dispatcher.UIThread.RunJobs();
      string small = ViewCapture.SavePng(window, name + "-1100");

      Assert.All([light, dark, small], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FiltersFlyout_CalendarOpenedAndUsed_StaysOpenAndEscapeClosesTheCalendarFirst()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SearchAsync(viewModel);
      Click(window, Find<ToggleButton>(window, "FiltersButton"));
      CalendarDatePicker picker = Find<CalendarDatePicker>(window, "FilterCreatedFrom");
      picker.BringIntoView();
      Dispatcher.UIThread.RunJobs();
      Click(window, picker.GetVisualDescendants().OfType<Button>().First());
      Assert.True(picker.IsDropDownOpen);

      Click(window, window.GetVisualDescendants().OfType<Calendar>().Single(c => c.IsEffectivelyVisible));
      Assert.True(viewModel.Search.Filters.Panel.IsOpen, "A click in the calendar is a click in the panel.");

      picker.IsDropDownOpen = true;
      picker.Focus();
      PressKey(window, Key.Escape, PhysicalKey.Escape);
      Assert.False(picker.IsDropDownOpen);
      Assert.True(viewModel.Search.Filters.Panel.IsOpen);

      PressKey(window, Key.Escape, PhysicalKey.Escape);
      Assert.False(viewModel.Search.Filters.Panel.IsOpen);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FiltersFlyout_PreviewPagePressed_Closes()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SearchAsync(viewModel);
      ClickRightPart(window, ResultRow(window, 0));
      Click(window, Find<ToggleButton>(window, "FiltersButton"));

      Find<PdfPageView>(window, "PreviewPageView").ReceiveMessage("pointer");

      Assert.False(viewModel.Search.Filters.Panel.IsOpen);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FiltersFlyout_AnotherScreenShown_IsClosedWhenTheSearchIsShownAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SearchAsync(viewModel);
      Click(window, Find<ToggleButton>(window, "FiltersButton"));
      Click(window, Find<Button>(window, "RailProcessing"));

      Click(window, Find<Button>(window, "RailSearch"));

      Assert.True(IsShown(window, "ResultsList"));
      Assert.False(IsShown(window, "FiltersPanel"), "From another screen, Search only goes to the search.");
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData("DetailsPanelButton", "Inspector")]
  [InlineData("StripToggle", "PageStrip")]
  public async Task DocumentFlyout_ToggleClickedTwice_LiesOverThePageThenClosesAndFocusesThePage(string toggleName, string panelName)
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      Active(viewModel).PagesPanel.TogglePin();
      Active(viewModel).PagesPanel.Dismiss();
      Dispatcher.UIThread.RunJobs();
      Control page = Find<Control>(window, "PageArea");
      Rect area = page.Bounds;
      ToggleButton toggle = Find<ToggleButton>(window, toggleName);

      Click(window, toggle);

      Assert.True(IsShown(window, panelName));
      Assert.Equal(area, page.Bounds);
      Assert.Equal(area.Height, Find<Control>(window, panelName).Bounds.Height);
      Assert.Equal(panelName == "Inspector", Find<Control>(window, panelName).IsKeyboardFocusWithin);

      Click(window, toggle);

      Assert.False(IsShown(window, panelName));
      Assert.False(toggle.IsChecked);
      Assert.True(Find<Control>(window, "ViewerPanel").IsKeyboardFocusWithin);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DocumentFlyouts_OneOpenedAfterTheOther_OnlyTheLastStaysOpen()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      Click(window, Find<Button>(window, "PagesPinButton"));
      Assert.True(Active(viewModel).PagesPanel.IsFlyout, "Unpinning leaves the strip open over the sheet.");

      Click(window, Find<ToggleButton>(window, "DetailsPanelButton"));
      Assert.True(IsShown(window, "Inspector"));
      Assert.False(IsShown(window, "PageStrip"));

      Click(window, Find<ToggleButton>(window, "StripToggle"));
      Assert.False(IsShown(window, "Inspector"));
      Assert.True(IsShown(window, "PageStrip"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task PagesFlyout_ThumbnailsClicked_TurnsThePagesAndStaysOpenWithItsPictures()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> sheets = AnswerBundleWithThumbnails(apiClient, 10423, 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, sheets[0]);
      DocumentViewModel document = Active(viewModel);
      await WaitForAsync(() => document.Thumbnails[0].Image is not null);

      Click(window, Find<Button>(window, "PagesPinButton"));
      await WaitForAsync(() => document.Thumbnails[0].Image is not null && document.Thumbnails[1].Image is not null);
      Click(window, ThumbnailButton(window, 1));
      Click(window, ThumbnailButton(window, 2));

      Assert.Equal(2, document.CurrentIndex);
      Assert.True(document.PagesPanel.IsFlyout);

      Click(window, Find<ToggleButton>(window, "StripToggle"));
      await WaitForAsync(() => !IsShown(window, "PageStrip"));
      Click(window, Find<ToggleButton>(window, "StripToggle"));
      await WaitForAsync(() => document.Thumbnails[2].Image is not null);

      Click(window, Find<Button>(window, "PagesPinButton"));
      Assert.True(document.PagesPanel.IsDocked);
      await WaitForAsync(() => document.Thumbnails[0].Image is not null);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DetailsFlyout_Escape_ClosesItFirstAndTheSecondPressGoesToTheSearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      Click(window, Find<ToggleButton>(window, "DetailsPanelButton"));

      PressKey(window, Key.Escape, PhysicalKey.Escape);

      Assert.False(IsShown(window, "Inspector"));
      Assert.True(IsShown(window, "ViewerPanel"));
      Assert.True(Find<Control>(window, "ViewerPanel").IsKeyboardFocusWithin);

      PressKey(window, Key.Escape, PhysicalKey.Escape);
      Assert.True(IsShown(window, "ResultsPanel"));
      Assert.Null(viewModel.Documents.ActiveDocument);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DetailsFlyout_EscapeFromThePage_ClosesItFirst()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      Click(window, Find<ToggleButton>(window, "DetailsPanelButton"));
      PdfPageView page = Find<PdfPageView>(window, "PageView");

      page.ReceiveMessage("key:Escape");
      Assert.False(IsShown(window, "Inspector"));
      Assert.True(IsShown(window, "ViewerPanel"));

      page.ReceiveMessage("key:Escape");
      Assert.True(IsShown(window, "ResultsPanel"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DetailsPin_PinnedAndUnpinned_DocksBesideThePageThenLiesOverIt()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      Control page = Find<Control>(window, "PageArea");
      double width = page.Bounds.Width;
      Click(window, Find<ToggleButton>(window, "DetailsPanelButton"));
      Click(window, Find<Button>(window, "InspectorTabText"));
      InspectorTab tab = Active(viewModel).Inspector.SelectedTab;

      Click(window, Find<Button>(window, "DetailsPinButton"));

      Assert.True(Active(viewModel).DetailsPanel.IsDocked);
      Assert.True(page.Bounds.Width < width, "Docked, Details takes room from the sheet.");
      Assert.Equal(tab, Active(viewModel).Inspector.SelectedTab);
      Click(window, page);
      Assert.True(IsShown(window, "Inspector"), "A docked panel stays on a click elsewhere.");

      Click(window, Find<Button>(window, "DetailsPinButton"));

      Assert.True(Active(viewModel).DetailsPanel.IsFlyout);
      Assert.Equal(width, page.Bounds.Width);
      Click(window, page);
      Assert.False(IsShown(window, "Inspector"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DetailsFlyout_TagPickerTypedIn_StaysOpenAndEscapeClosesThePickerFirst()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient);
    TagSummary legal = LegalTag;
    apiClient.Setup(c => c.GetAddableTagsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new AddableTags([legal], null));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      Click(window, Find<ToggleButton>(window, "DetailsPanelButton"));
      await WaitForAsync(() => Active(viewModel).Inspector.Details is not null && Find<Button>(window, "AddTagButton").IsEffectivelyEnabled);
      Click(window, Find<Button>(window, "AddTagButton"));
      Popup popup = Find<Popup>(window, "AddTagPopup");
      await WaitForAsync(() => popup.IsOpen);
      TextBox box = popup.Child?.GetVisualDescendants().OfType<TextBox>().First()
        ?? throw new InvalidOperationException("The picker has no text box.");

      Click(window, box);
      window.KeyTextInput("Leg");

      Assert.Equal("Leg", box.Text);
      Assert.True(popup.IsOpen);
      Assert.True(IsShown(window, "Inspector"));

      PressKey(window, Key.Escape, PhysicalKey.Escape);
      Assert.False(popup.IsOpen);
      Assert.True(IsShown(window, "Inspector"), "Escape closes the picker only.");

      PressKey(window, Key.Escape, PhysicalKey.Escape);
      Assert.False(IsShown(window, "Inspector"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DetailsFlyout_TitleEditedAndClickedElsewhere_SavesFirstAndClosesOnTheNextClick()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient);
    apiClient.Setup(c => c.UpdateBundlePropertiesAsync(bundleId, 1, It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundlePropertiesSave(new BundleProperties(2, "Harbor lease", null, TheirChangeAt, BundleDetails.CreatedByYou), false));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      TextBox box = await EditTitleInFlyoutAsync(window, viewModel, bundleId);
      window.KeyTextInput("Harbor lease");

      Click(window, Find<TextBlock>(window, "PageCountText"));
      await WaitForAsync(() => !box.IsVisible && Active(viewModel).Inspector.Properties.HasUnfinishedEdit is false);

      Assert.Equal("Harbor lease", Find<TextBlock>(window, "InspectorTitleText").Text);
      Assert.True(IsShown(window, "Inspector"), "The click that ends the edit leaves the panel open.");

      Click(window, Find<TextBlock>(window, "PageCountText"));
      Assert.False(IsShown(window, "Inspector"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DetailsFlyout_EscapeWhileEditingTheTitle_CancelsTheEditFirst()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      TextBox box = await EditTitleInFlyoutAsync(window, viewModel, bundleId);
      window.KeyTextInput("Something else");

      PressKey(window, Key.Escape, PhysicalKey.Escape);

      Assert.False(box.IsVisible);
      Assert.True(IsShown(window, "Inspector"));
      Assert.Equal("Lease agreement", Find<TextBlock>(window, "InspectorTitleText").Text);

      PressKey(window, Key.Escape, PhysicalKey.Escape);
      Assert.False(IsShown(window, "Inspector"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task PagePressed_TwoDocumentsSideBySideWithFlyouts_ClosesBoth()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10424);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await viewModel.Documents.OpenAsync(bundles[1], bundles[1], null, DocumentPlacement.Beside);
      await WaitForAsync(() => ShownPages(window).Count == 2);
      foreach (DocumentViewModel document in viewModel.Documents.Documents)
      {
        document.DetailsPanel.Toggle();
      }

      Dispatcher.UIThread.RunJobs();
      Assert.All(viewModel.Documents.Documents, d => Assert.True(d.DetailsPanel.IsFlyout));

      ShownPages(window)[0].ReceiveMessage("pointer");

      Assert.All(viewModel.Documents.Documents, d => Assert.False(d.DetailsPanel.IsOpen));
      Assert.False(IsShown(window, "Inspector"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DetailsFlyout_AnotherTabShown_ClosesAndADockedStripStays()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10424);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      DocumentViewModel first = Active(viewModel);
      await OpenDocumentAsync(window, viewModel, bundles[1]);
      DocumentViewModel second = Active(viewModel);
      Click(window, Find<ToggleButton>(window, "DetailsPanelButton"));
      Assert.True(second.DetailsPanel.IsFlyout);

      // By keyboard: the click on a tab would close the flyout by itself.
      viewModel.Documents.Activate(first);
      await WaitForAsync(() => ReferenceEquals(viewModel.Documents.ActiveDocument, first) && IsShown(window, "ViewerPanel"));

      Assert.False(second.DetailsPanel.IsOpen);
      Assert.False(IsShown(window, "Inspector"));
      Assert.True(second.PagesPanel.IsDocked);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task MoreMenuDetails_CompactToolbarClickedTwice_OpensAndClosesTheFlyout()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await viewModel.Documents.OpenAsync(bundles[0], bundles[0], null, DocumentPlacement.Beside);
      await WaitForAsync(() => IsShown(window, "MoreToolsButton"));
      DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);

      ChooseMore(window, "MoreDetailsItem");
      Assert.True(document.DetailsPanel.IsFlyout);

      ChooseMore(window, "MoreDetailsItem");
      Assert.False(document.DetailsPanel.IsOpen);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task MoreMenuOcrText_CompactToolbarClickedTwice_ShowsAndHidesTheOcrText()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await viewModel.Documents.OpenAsync(bundles[0], bundles[0], null, DocumentPlacement.Beside);
      await WaitForAsync(() => IsShown(window, "MoreToolsButton"));
      DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);
      document.ReportPage(new PageInfo(100, true, true, 0));

      ChooseMore(window, "MoreOcrTextItem");
      Assert.True(document.ShowOcrText);
      Assert.True(document.View.ShowOcrText);

      ChooseMore(window, "MoreOcrTextItem");
      Assert.False(document.ShowOcrText);
      Assert.False(document.View.ShowOcrText);
    }
    finally
    {
      window.Close();
    }
  }

  private static void ChooseMore(Window window, string itemName)
  {
    Button more = Find<Button>(window, "MoreToolsButton");
    Click(window, more);
    MenuFlyout menu = Assert.IsType<MenuFlyout>(more.Flyout);
    Assert.True(menu.IsOpen);
    ClickInItsPopup(menu.Items.OfType<MenuItem>().Single(i => i.Name == itemName));
  }

  private static async Task<TextBox> EditTitleInFlyoutAsync(MainWindow window, MainWindowViewModel viewModel, Guid bundleId)
  {
    await OpenDocumentAsync(window, viewModel, bundleId);
    Click(window, Find<ToggleButton>(window, "DetailsPanelButton"));
    await WaitForAsync(() => Find<TextBlock>(window, "InspectorTitleText").Text == "Lease agreement" && Find<Button>(window, "InspectorEditButton").IsEffectivelyEnabled);
    Click(window, Find<Button>(window, "InspectorEditButton"));
    TextBox box = Find<TextBox>(window, "InspectorTitleBox");
    await WaitForAsync(() => box.IsVisible && box.IsFocused);
    return box;
  }

  private static async Task SearchAsync(MainWindowViewModel viewModel, int count = 3)
  {
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.Search.Query = "lease";
    await viewModel.Search.SearchCommand.ExecuteAsync(null);
    await WaitForAsync(() => viewModel.Search.Results.Count == count);
  }

  private static List<PdfPageView> ShownPages(Window window)
  {
    Dispatcher.UIThread.RunJobs();
    return [.. window.GetVisualDescendants().OfType<PdfPageView>().Where(p => p.Name == "PageView" && p.IsEffectivelyVisible)];
  }

  private static List<CheckBox> FileTypeBoxes(Window window)
  {
    Dispatcher.UIThread.RunJobs();
    return [.. Find<ItemsControl>(window, "FilterFileTypes").GetVisualDescendants().OfType<CheckBox>()];
  }

  // Right of a flyout that lies over the row's left part.
  private static void ClickRightPart(Window window, Control row)
  {
    Dispatcher.UIThread.RunJobs();
    Point point = row.TranslatePoint(new Point(row.Bounds.Width - 30, row.Bounds.Height / 2), window)
      ?? throw new InvalidOperationException("The row is not in the window.");
    window.MouseDown(point, MouseButton.Left);
    window.MouseUp(point, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
  }
}