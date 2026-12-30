using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Help;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Viewer;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Help;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests;

// HELP-1: the top bar's Help menu and its dialogs. SEARCH-19: the preview's Similar tab.
public sealed partial class MainWindowTests
{
  private static readonly ThirdPartyNotice OverviewNotice = new(FolderThirdPartyNotices.OverviewName, "README.md");
  private static readonly ThirdPartyNotice AvaloniaNotice = new("avalonia.txt", "licenses/avalonia.txt");

  [AvaloniaFact]
  public async Task HelpButton_SignedOut_IsEnabledAndOpensTheMenu()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Button help = Find<Button>(window, "HelpButton");

      Click(window, help);

      Assert.True(help.IsEffectivelyEnabled);
      Assert.Equal("Help", AutomationProperties.GetName(help));
      MenuFlyout menu = Assert.IsType<MenuFlyout>(help.Flyout);
      Assert.True(menu.IsOpen);
      Assert.Equal(
        ["Keyboard shortcuts", "Search syntax", "User guide", "About Scrinium"],
        menu.Items.OfType<MenuItem>().Select(i => i.Header as string).ToList());
      menu.Hide();
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task HelpMenu_UserGuide_NamesTheConfiguredAddress()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Click(window, Find<Button>(window, "HelpButton"));

      Assert.Equal(ScriniumClientOptions.DefaultUserGuideUrl, ToolTip.GetTip(HelpMenuItem(window, "HelpUserGuideItem")));
      CloseHelpMenu(window);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task HelpMenu_KeyboardShortcuts_OpensADialogListingEveryGroupAndEscClosesIt()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Click(window, Find<Button>(window, "HelpButton"));

      ClickMenuItem(window, "HelpShortcutsItem");

      KeyboardShortcutsWindow dialog = Assert.IsType<KeyboardShortcutsWindow>(Assert.Single(window.OwnedWindows));
      List<string?> texts = TextsIn(dialog);
      Assert.All(KeyboardShortcuts.Groups, g => Assert.Contains(g.Title, texts));
      Assert.Contains("Go to the search box", texts);
      Assert.Contains("Ctrl+K", texts);
      string path = ViewCapture.SavePng(dialog, "help-keyboard-shortcuts");
      Assert.True(File.Exists(path));

      dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
      Dispatcher.UIThread.RunJobs();

      Assert.Empty(window.OwnedWindows);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task HelpMenu_About_ShowsTheVersionLicenseAndTheFirstNoticeAndSelectingAnotherShowsItsText()
  {
    Mock<IThirdPartyNotices> notices = new();
    notices.Setup(n => n.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([OverviewNotice, AvaloniaNotice]);
    notices.Setup(n => n.ReadAsync(OverviewNotice, It.IsAny<CancellationToken>())).ReturnsAsync("Third-party software overview");
    notices.Setup(n => n.ReadAsync(AvaloniaNotice, It.IsAny<CancellationToken>())).ReturnsAsync("The MIT License (MIT) Avalonia");
    (MainWindow window, MainWindowViewModel viewModel) = Show(new Mock<IScriniumApiClient>().Object, notices: notices.Object);
    try
    {
      Click(window, Find<Button>(window, "HelpButton"));

      ClickMenuItem(window, "HelpAboutItem");

      AboutWindow dialog = Assert.IsType<AboutWindow>(Assert.Single(window.OwnedWindows));
      await WaitForAsync(() => NamedControlFinder.Find<SelectableTextBlock>(dialog, "NoticeTextBlock").Text == "Third-party software overview");
      Assert.Equal("Version 1.0.0 (abc1234)", NamedControlFinder.Find<TextBlock>(dialog, "AboutVersionText").Text);
      Assert.Equal(HelpViewModel.LicenseText, NamedControlFinder.Find<TextBlock>(dialog, "AboutLicenseText").Text);
      ListBox list = NamedControlFinder.Find<ListBox>(dialog, "NoticesList");
      Assert.Equal(2, list.ItemCount);

      viewModel.Help.SelectedNotice = AvaloniaNotice;
      await viewModel.Help.NoticeTextLoading;
      Dispatcher.UIThread.RunJobs();

      Assert.Equal("The MIT License (MIT) Avalonia", NamedControlFinder.Find<SelectableTextBlock>(dialog, "NoticeTextBlock").Text);
      string path = ViewCapture.SavePng(dialog, "help-about");
      Assert.True(File.Exists(path));
      dialog.Close();
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task HelpMenu_SearchSyntax_OpensTheSearchBoxsSyntaxHelp()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Click(window, Find<Button>(window, "HelpButton"));

      ClickMenuItem(window, "HelpSearchSyntaxItem");

      Flyout flyout = Assert.IsType<Flyout>(Find<Button>(window, "SearchHelpButton").Flyout);
      Assert.True(flyout.IsOpen);
      flyout.Hide();
    }
    finally
    {
      window.Close();
    }
  }

  // The listed keys are the ones the window and the viewer handle.
  [Fact]
  public void KeyboardShortcuts_ListedGestures_AreHandledByTheApp()
  {
    Assert.True(MainWindow.IsFocusSearchGesture(Key.K, KeyModifiers.Control));
    Assert.True(MainWindow.IsRefreshGesture(Key.F5, KeyModifiers.None));
    Assert.Equal(TabGesture.Next, MainWindow.TabGestureOf(Key.Tab, KeyModifiers.Control));
    Assert.Equal(TabGesture.Previous, MainWindow.TabGestureOf(Key.Tab, KeyModifiers.Control | KeyModifiers.Shift));
    Assert.Equal(TabGesture.CloseActive, MainWindow.TabGestureOf(Key.W, KeyModifiers.Control));
    Assert.Equal(TabGesture.CloseActive, MainWindow.TabGestureOf(Key.F4, KeyModifiers.Control));
    Assert.Equal(ViewerKeyAction.Previous, ViewerKeys.FromKey(Key.Left));
    Assert.Equal(ViewerKeyAction.Previous, ViewerKeys.FromKey(Key.PageUp));
    Assert.Equal(ViewerKeyAction.Next, ViewerKeys.FromKey(Key.Right));
    Assert.Equal(ViewerKeyAction.Next, ViewerKeys.FromKey(Key.PageDown));
    Assert.Equal(ViewerKeyAction.First, ViewerKeys.FromKey(Key.Home));
    Assert.Equal(ViewerKeyAction.Last, ViewerKeys.FromKey(Key.End));
    Assert.Equal(ViewerKeyAction.FocusFind, ViewerKeys.FromKey(Key.F, KeyModifiers.Control));
    Assert.Equal(ViewerKeyAction.FindNext, ViewerKeys.FromKey(Key.F3));
    Assert.Equal(ViewerKeyAction.FindPrevious, ViewerKeys.FromKey(Key.F3, KeyModifiers.Shift));
    Assert.Equal(ViewerKeyAction.ZoomIn, ViewerKeys.FromKey(Key.OemPlus, KeyModifiers.Control));
    Assert.Equal(ViewerKeyAction.ZoomOut, ViewerKeys.FromKey(Key.OemMinus, KeyModifiers.Control));
    Assert.Equal(ViewerKeyAction.ResetZoom, ViewerKeys.FromKey(Key.D0, KeyModifiers.Control));
    Assert.Equal(ViewerKeyAction.BackToSearch, ViewerKeys.FromKey(Key.Escape));
    Assert.True(FilterOptionControl.IsMinus(new KeyEventArgs { Key = Key.OemMinus, KeySymbol = "-" }));
    Assert.True(FilterOptionControl.IsMinus(new KeyEventArgs { Key = Key.Subtract }));
    Assert.False(FilterOptionControl.IsMinus(new KeyEventArgs { Key = Key.OemMinus, KeyModifiers = KeyModifiers.Control }));
    string[] listed = KeyboardShortcuts.Groups.SelectMany(g => g.Shortcuts).Select(s => s.Keys).ToArray();
    Assert.Contains("Ctrl+K", listed);
    Assert.Contains("F5", listed);
    Assert.Contains("F3, Shift+F3", listed);
    Assert.Contains("Ctrl+0", listed);
    Assert.Contains("T", listed);
    Assert.Contains("Y", listed);
    Assert.Contains("Shift+T", listed);
    Assert.Contains("Ctrl+Z", listed);
    Assert.Contains("Shift+Enter", listed);
    Assert.Contains("Ctrl+A, Ctrl+Shift+A", listed);
    Assert.Contains("S", listed);
    Assert.Contains("T, Y, S", listed);
    Assert.Contains("R", listed);
    Assert.Contains("F6, F7", listed);
    Assert.Contains("Ctrl+G", listed);
    Assert.Contains("Ctrl+1, Ctrl+2, Ctrl+3", listed);
    Assert.Contains("Ctrl+4, Ctrl+5", listed);
    Assert.Contains("Ctrl+comma", listed);
    Assert.Contains("Ctrl+U", listed);
    Assert.Contains("Ctrl+/", listed);
    Assert.Contains("Ctrl+Shift+F", listed);
    Assert.Contains("Ctrl+Shift+X", listed);
    Assert.Contains("Minus", listed);
    Assert.Contains("Ctrl+Shift+1, 2, 3", listed);
  }

  [AvaloniaFact]
  public async Task PreviewSimilarTab_Clicked_ListsTheSimilarDocumentsAndAClickOpensOne()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid otherBundle, Guid otherChild) = AnswerViewer(apiClient, 10500);
    Guid bundleId = Guid.NewGuid();
    apiClient.Setup(c => c.GetBundleSheetsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(bundleId, 10423, [new BundleSheet(bundleId, 1)]));
    apiClient.Setup(c => c.GetSimilarAsync(bundleId, PreviewViewModel.SimilarCount, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SimilarDocuments(bundleId, [new SearchHit(otherChild, otherBundle, 2, 10500, "Rental.pdf", "application/pdf", FileTitle: "Rental agreement")]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      AnswerSearchWith(apiClient, FactsHit(10423, 1, "Lease.pdf", null) with { BundleId = bundleId, SheetId = bundleId });
      await viewModel.Search.SearchCommand.ExecuteAsync(null);
      viewModel.Search.SelectedResult = viewModel.Search.Results[0];
      await WaitForAsync(() => viewModel.Search.Preview.IsOpen && !viewModel.Search.Preview.IsLoading);

      Click(window, Find<Button>(window, "PreviewTabSimilar"));
      await WaitForAsync(() => IsShown(window, "PreviewSimilarPanel") && TextsIn(Find<Control>(window, "PreviewSimilarList")).Contains("Rental agreement"));

      Assert.False(IsShown(window, "PreviewPagePanel"));
      Assert.Contains("selected", Find<Button>(window, "PreviewTabSimilar").Classes);
      Assert.False(IsShown(window, "PreviewSimilarNote"));
      string path = ViewCapture.SavePng(window, "preview-similar");
      Assert.True(File.Exists(path));

      Button row = Find<Control>(window, "PreviewSimilarList").GetVisualDescendants().OfType<Button>().Single();
      Click(window, row);
      await WaitForAsync(() => viewModel.Documents.ActiveDocument?.BundleId == otherBundle && viewModel.Documents.ActiveDocument.PageLabel == "Sheet 2 of 2");
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task PreviewSimilarTab_NothingSimilar_ShowsTheNote()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    apiClient.Setup(c => c.GetSimilarAsync(bundleId, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(new SimilarDocuments(bundleId, []));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      AnswerSearchWith(apiClient, FactsHit(10423, 1, "Lease.pdf", null) with { BundleId = bundleId, SheetId = bundleId });
      await viewModel.Search.SearchCommand.ExecuteAsync(null);
      viewModel.Search.SelectedResult = viewModel.Search.Results[0];
      await WaitForAsync(() => viewModel.Search.Preview.IsOpen && !viewModel.Search.Preview.IsLoading);

      Click(window, Find<Button>(window, "PreviewTabSimilar"));
      await WaitForAsync(() => IsShown(window, "PreviewSimilarNote"));

      Assert.Equal(PreviewViewModel.NoSimilarNote, Find<TextBlock>(window, "PreviewSimilarNote").Text);
    }
    finally
    {
      window.Close();
    }
  }

  private static MenuItem HelpMenuItem(Window window, string name) =>
    Assert.IsType<MenuFlyout>(Find<Button>(window, "HelpButton").Flyout).Items.OfType<MenuItem>().Single(i => i.Name == name);

  // The menu is in a popup the window's mouse can't reach; the item raises its own Click, as a click on it would.
  private static void ClickMenuItem(Window window, string name)
  {
    MenuItem item = HelpMenuItem(window, name);
    CloseHelpMenu(window);
    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    Dispatcher.UIThread.RunJobs();
  }

  private static void CloseHelpMenu(Window window)
  {
    Find<Button>(window, "HelpButton").Flyout?.Hide();
    Dispatcher.UIThread.RunJobs();
  }
}