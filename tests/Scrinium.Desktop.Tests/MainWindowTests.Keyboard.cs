using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Viewer;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Help;

namespace Scrinium.Desktop.Tests;

// UI-31: tagging and typing from the results with keys only, and the app's other keys.
public sealed partial class MainWindowTests
{
  private const RawInputModifiers CtrlShift = RawInputModifiers.Control | RawInputModifiers.Shift;

  [AvaloniaFact]
  public async Task ResultKeys_TagTwoThenDownThenLastTagThenUndo_NeedsNoMouse()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (MainWindow window, MainWindowViewModel viewModel) = await ShowResultsAsync(apiClient);
    try
    {
      Popup popup = Find<Popup>(window, "RowTagPopup");
      PressKey(window, Key.T, PhysicalKey.T);
      await WaitForAsync(() => popup.IsOpen && PopupDescendant<TextBox>(popup, "TagPickerFilterBox").IsFocused);
      Assert.Equal("Tag \u201COne\u201D", PopupDescendant<TextBlock>(popup, "RowTagHeading").Text);
      string picker = ViewCapture.SavePng(window, "keyboard-row-tag-picker");

      window.KeyTextInput("fin");
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      window.KeyTextInput("leg");
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      Assert.True(popup.IsOpen);
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      Assert.False(popup.IsOpen);

      Assert.Equal(["Finance", "Legal"], viewModel.Search.Results[0].Tags.Select(t => t.Name));
      Assert.Equal("Added \u201CLegal\u201D to \u201COne\u201D", Find<TextBlock>(window, "RowChangeText").Text);
      Assert.True(IsShown(window, "RowChangeBar"));
      Assert.False(IsShown(window, "SelectionBar"));
      Assert.Empty(viewModel.Documents.Documents);
      string bar = ViewCapture.SavePng(window, "keyboard-row-change-bar");

      PressKey(window, Key.Down, PhysicalKey.ArrowDown);
      Assert.Equal(1, Find<ListBox>(window, "ResultsList").SelectedIndex);
      PressKey(window, Key.T, PhysicalKey.T, RawInputModifiers.Shift);
      Assert.Equal(["Legal"], viewModel.Search.Results[1].Tags.Select(t => t.Name));

      PressKey(window, Key.Z, PhysicalKey.Z, RawInputModifiers.Control);
      Assert.Empty(viewModel.Search.Results[1].Tags);
      Assert.Equal(["Finance", "Legal"], viewModel.Search.Results[0].Tags.Select(t => t.Name));
      Assert.All([picker, bar], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultKeys_EscapeInAPicker_ClosesItAndTheRowHasTheFocusAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (MainWindow window, MainWindowViewModel viewModel) = await ShowResultsAsync(apiClient);
    try
    {
      foreach ((Key key, PhysicalKey physical, string name) in new[] { (Key.T, PhysicalKey.T, "RowTagPopup"), (Key.Y, PhysicalKey.Y, "BulkTypePopup") })
      {
        PressKey(window, key, physical);
        Popup popup = Find<Popup>(window, name);
        await WaitForAsync(() => popup.IsOpen);
        Assert.Same(ResultRow(window, 0), popup.PlacementTarget);

        PressKey(window, Key.Escape, PhysicalKey.Escape);

        Assert.False(popup.IsOpen);
        Assert.True(ResultRow(window, 0).IsKeyboardFocusWithin, name);
        Assert.True(viewModel.Search.Preview.IsOpen, "Escape closed the picker only.");
      }
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultKeys_TypeByTypingAndByArrows_SetsIt()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (MainWindow window, MainWindowViewModel viewModel) = await ShowResultsAsync(apiClient);
    try
    {
      Popup popup = Find<Popup>(window, "BulkTypePopup");
      PressKey(window, Key.Y, PhysicalKey.Y);
      await WaitForAsync(() => popup.IsOpen && PopupDescendant<TextBox>(popup, "BulkTypeFilterBox").IsFocused);
      string shown = ViewCapture.SavePng(window, "keyboard-row-type-picker");
      window.KeyTextInput("inv");
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      await WaitForAsync(() => viewModel.Search.Results[0].DocumentTypeName == "Invoice");
      Assert.False(popup.IsOpen);

      PressKey(window, Key.Down, PhysicalKey.ArrowDown);
      PressKey(window, Key.Y, PhysicalKey.Y);
      await WaitForAsync(() => popup.IsOpen && PopupDescendant<TextBox>(popup, "BulkTypeFilterBox").IsFocused);
      PressKey(window, Key.Down, PhysicalKey.ArrowDown);
      PressKey(window, Key.Down, PhysicalKey.ArrowDown);
      Assert.Equal("Contract", PopupButtons(popup).Single(b => b.IsFocused).Content);
      PressKey(window, Key.Up, PhysicalKey.ArrowUp);
      Assert.Equal("No type", PopupButtons(popup).Single(b => b.IsFocused).Content);
      PressKey(window, Key.Down, PhysicalKey.ArrowDown);
      PressKey(window, Key.Enter, PhysicalKey.Enter);

      await WaitForAsync(() => viewModel.Search.Results[1].DocumentTypeName == "Contract");
      Assert.True(new FileInfo(shown).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultKeys_Ticked_TagAndTypeOpenAtTheSelectionBarAndApplyToAll()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (MainWindow window, MainWindowViewModel viewModel) = await ShowResultsAsync(apiClient);
    try
    {
      PressKey(window, Key.A, PhysicalKey.A, RawInputModifiers.Control);
      Assert.Equal("3 selected", Find<TextBlock>(window, "SelectionCountText").Text);

      PressKey(window, Key.T, PhysicalKey.T);
      Popup tags = Find<Popup>(window, "BulkTagPopup");
      await WaitForAsync(() => tags.IsOpen && PopupDescendant<TextBox>(tags, "TagPickerFilterBox").IsFocused);
      window.KeyTextInput("fin");
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      await WaitForAsync(() => viewModel.Search.Bulk.ResultText == "Tagged 3 documents");
      Assert.False(tags.IsOpen);
      Assert.False(IsShown(window, "RowChangeBar"));
      Assert.True(Find<ListBox>(window, "ResultsList").IsKeyboardFocusWithin);

      PressKey(window, Key.Y, PhysicalKey.Y);
      Popup types = Find<Popup>(window, "BulkTypePopup");
      await WaitForAsync(() => types.IsOpen);
      Assert.Same(Find<Button>(window, "BulkTypeButton"), types.PlacementTarget);
      PressKey(window, Key.Escape, PhysicalKey.Escape);

      PressKey(window, Key.A, PhysicalKey.A, CtrlShift);
      Assert.False(IsShown(window, "SelectionBar"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultKeys_CreateATag_KeepsTheFocusInThePicker()
  {
    Mock<IScriniumApiClient> apiClient = new();
    TagSummary intake = new(Guid.NewGuid(), "Intake", "amber", null, false);
    apiClient.Setup(c => c.CreateTagAsync("Intake", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new TagCreated(intake, AlreadyExisted: false));
    (MainWindow window, MainWindowViewModel viewModel) = await ShowResultsAsync(apiClient);
    try
    {
      Popup popup = Find<Popup>(window, "RowTagPopup");
      PressKey(window, Key.T, PhysicalKey.T);
      await WaitForAsync(() => popup.IsOpen && PopupDescendant<TextBox>(popup, "TagPickerFilterBox").IsFocused);
      window.KeyTextInput("Intake");
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      apiClient.Verify(c => c.CreateTagAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

      PressKey(window, Key.Down, PhysicalKey.ArrowDown);
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      Assert.True(PopupDescendant<Button>(popup, "TagPickerConfirmCreate").IsFocused);
      PressKey(window, Key.Escape, PhysicalKey.Escape);
      Assert.True(popup.IsOpen, "Escape leaves the colour choice first.");
      Assert.True(PopupDescendant<TextBox>(popup, "TagPickerFilterBox").IsFocused);
      PressKey(window, Key.Down, PhysicalKey.ArrowDown);
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      PressKey(window, Key.Enter, PhysicalKey.Enter);

      await WaitForAsync(() => viewModel.Search.Results[0].Tags.Any(t => t.Name == "Intake"));
      Assert.True(PopupDescendant<TextBox>(popup, "TagPickerFilterBox").IsFocused);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultKeys_ShiftEnter_OpensTheResultInAWindowOfItsOwn()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient, FactsHit(10423, 1, "Lease.pdf", null) with { BundleId = bundleId, SheetId = bundleId });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);
      ClickNearLeft(window, ResultRow(window, 0));

      PressKey(window, Key.Enter, PhysicalKey.Enter, RawInputModifiers.Shift);

      await FloatingWindowAsync(window);
      Assert.Equal(bundleId, viewModel.Documents.ActiveDocument?.BundleId);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ShellKeys_Screens_ShowEachFromAnywhere()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);

      PressCtrl(window, Key.D1, PhysicalKey.Digit1);
      Assert.True(viewModel.IsHomeShown);
      PressCtrl(window, Key.D2, PhysicalKey.Digit2);
      Assert.True(viewModel.IsRailSearchActive);
      Assert.False(viewModel.Search.Filters.Panel.IsOpen);
      PressCtrl(window, Key.D4, PhysicalKey.Digit4);
      Assert.True(viewModel.IsProcessingShown);
      PressCtrl(window, Key.D3, PhysicalKey.Digit3);
      Assert.True(viewModel.IsRailOpenActive);
      PressCtrl(window, Key.OemComma, PhysicalKey.Comma);
      Assert.True(viewModel.IsPreferencesShown);

      // No Admin for this user: the key does nothing, as the hidden button.
      PressCtrl(window, Key.D5, PhysicalKey.Digit5);
      Assert.True(viewModel.IsPreferencesShown);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void ShellKeys_SignedOut_OnlyWhatNeedsNoSignInWorks()
  {
    Mock<IFilePicker> picker = new();
    (MainWindow window, MainWindowViewModel viewModel) = Show(new Mock<IScriniumApiClient>().Object, filePicker: picker.Object);
    try
    {
      PressCtrl(window, Key.D1, PhysicalKey.Digit1);
      PressCtrl(window, Key.D4, PhysicalKey.Digit4);
      PressCtrl(window, Key.D3, PhysicalKey.Digit3);
      PressCtrl(window, Key.U, PhysicalKey.U);
      PressKey(window, Key.F, PhysicalKey.F, CtrlShift);

      Assert.True(viewModel.IsRailSearchActive);
      Assert.False(viewModel.Search.Filters.Panel.IsOpen);
      picker.Verify(p => p.PickFilesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ShellKeys_UploadAndShortcuts_OpenThem()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearchWith(apiClient);
    Mock<IFilePicker> picker = new();
    picker.Setup(p => p.PickFilesAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), picker.Object);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      PressCtrl(window, Key.U, PhysicalKey.U);
      picker.Verify(p => p.PickFilesAsync(It.IsAny<CancellationToken>()), Times.Once);

      PressCtrl(window, Key.OemQuestion, PhysicalKey.Slash);
      Window dialog = Assert.IsType<KeyboardShortcutsWindow>(Assert.Single(window.OwnedWindows));
      Assert.True(new FileInfo(ViewCapture.SavePng(dialog, "keyboard-shortcuts-dialog")).Length > 0);
      dialog.Close();
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SearchBox_Down_GoesToTheFirstResultAndTTagsIt()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (MainWindow window, MainWindowViewModel viewModel) = await ShowResultsAsync(apiClient);
    try
    {
      ListBox list = Find<ListBox>(window, "ResultsList");
      list.SelectedIndex = -1;
      PressCtrl(window, Key.K, PhysicalKey.K);
      Assert.True(Find<TextBox>(window, "SearchBox").IsFocused);

      PressKey(window, Key.Down, PhysicalKey.ArrowDown);

      Assert.Equal(0, list.SelectedIndex);
      Assert.True(ResultRow(window, 0).IsKeyboardFocusWithin);
      PressKey(window, Key.T, PhysicalKey.T);
      await WaitForAsync(() => viewModel.Search.Tagging.IsOpen);

      viewModel.Search.Tagging.Close();
      Dispatcher.UIThread.RunJobs();
      list.SelectedIndex = 1;
      PressCtrl(window, Key.K, PhysicalKey.K);
      PressKey(window, Key.Down, PhysicalKey.ArrowDown);
      Assert.Equal(1, list.SelectedIndex);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SearchBox_DownWithoutResultsOnScreen_KeepsTheFocus()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (MainWindow window, MainWindowViewModel viewModel) = await ShowResultsAsync(apiClient);
    try
    {
      viewModel.ShowProcessingCommand.Execute(null);
      Dispatcher.UIThread.RunJobs();
      PressCtrl(window, Key.K, PhysicalKey.K);
      PressKey(window, Key.Down, PhysicalKey.ArrowDown);
      Assert.True(Find<TextBox>(window, "SearchBox").IsFocused);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ShellKeys_SearchScreen_SwitchViewsFiltersAndClear()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (MainWindow window, MainWindowViewModel viewModel) = await ShowResultsAsync(apiClient);
    try
    {
      PressKey(window, Key.D2, PhysicalKey.Digit2, CtrlShift);
      Assert.True(viewModel.Search.IsTableView);
      Assert.True(Find<ListBox>(window, "ResultsTable").IsKeyboardFocusWithin);
      PressKey(window, Key.D3, PhysicalKey.Digit3, CtrlShift);
      Assert.True(viewModel.Search.IsGridView);
      PressKey(window, Key.D1, PhysicalKey.Digit1, CtrlShift);
      Assert.True(viewModel.Search.IsListView);

      PressKey(window, Key.F, PhysicalKey.F, CtrlShift);
      Assert.True(viewModel.Search.Filters.Panel.IsOpen);
      PressKey(window, Key.F, PhysicalKey.F, CtrlShift);
      Assert.False(viewModel.Search.Filters.Panel.IsOpen);
      Assert.True(Find<ListBox>(window, "ResultsList").IsKeyboardFocusWithin);

      viewModel.Search.Filters.AddTagFilter(FinanceTag.Id, FinanceTag.Name, FinanceTag.Color);
      Assert.Equal(1, viewModel.Search.Filters.ActiveCount);
      PressKey(window, Key.X, PhysicalKey.X, CtrlShift);
      Assert.Equal(0, viewModel.Search.Filters.ActiveCount);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DocumentKeys_PanelsRotateAndPageBox_Work()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      DocumentViewModel document = Active(viewModel);

      bool pages = document.PagesPanel.IsOpen;
      PressKey(window, Key.F6, PhysicalKey.F6);
      Assert.NotEqual(pages, document.PagesPanel.IsOpen);
      PressKey(window, Key.F6, PhysicalKey.F6);
      Assert.Equal(pages, document.PagesPanel.IsOpen);
      PressKey(window, Key.F7, PhysicalKey.F7);
      Assert.True(document.DetailsPanel.IsOpen);
      PressKey(window, Key.F7, PhysicalKey.F7);
      Assert.False(document.DetailsPanel.IsOpen);

      PressKey(window, Key.R, PhysicalKey.R);
      Assert.Equal(90, document.Rotation);
      PressCtrl(window, Key.G, PhysicalKey.G);
      TextBox box = Find<TextBox>(window, "PageBox");
      Assert.True(box.IsFocused);
      PressKey(window, Key.R, PhysicalKey.R);
      Assert.Equal(90, document.Rotation);
      window.KeyTextInput("2");
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      await WaitForAsync(() => document.CurrentIndex == 1);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task DocumentKeys_TagAndType_OpenThePickersInDetails(bool fromThePage)
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient);
    AnswerLists(apiClient);
    apiClient.Setup(c => c.GetAddableTagsAsync(bundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new AddableTags([LegalTag], null));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      PdfPageView page = Find<PdfPageView>(window, "PageView");
      void Press(Key key, PhysicalKey physical)
      {
        if (fromThePage)
        {
          page.ReceiveMessage("key:" + key);
        }
        else
        {
          PressKey(window, key, physical);
        }
      }

      Press(Key.T, PhysicalKey.T);
      Popup tags = Find<Popup>(window, "AddTagPopup");
      await WaitForAsync(() => tags.IsOpen && PopupDescendant<TextBox>(tags, "TagPickerFilterBox").IsFocused);
      window.KeyTextInput("leg");
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      await WaitForAsync(() => TagChipNames(window).Contains("Legal"));
      Assert.True(tags.IsOpen);
      PressKey(window, Key.Escape, PhysicalKey.Escape);
      Assert.False(tags.IsOpen);

      Press(Key.Y, PhysicalKey.Y);
      Popup types = Find<Popup>(window, "DocumentTypePopup");
      await WaitForAsync(() => types.IsOpen && PopupDescendant<TextBox>(types, "DocumentTypeFilterBox").IsFocused);
      PressKey(window, Key.Escape, PhysicalKey.Escape);
      Assert.False(types.IsOpen);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ShellKeys_PressedInThePage_ReachTheWindow()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      PdfPageView page = Find<PdfPageView>(window, "PageView");

      page.ReceiveMessage("key:Control+4");
      Assert.True(viewModel.IsProcessingShown);
      PressCtrl(window, Key.D3, PhysicalKey.Digit3);
      page.ReceiveMessage("key:Control+K");
      Assert.True(Find<TextBox>(window, "SearchBox").IsFocused);
      page.ReceiveMessage("key:Control+W");
      Assert.Empty(viewModel.Documents.Documents);
    }
    finally
    {
      window.Close();
    }
  }

  // Three results with no tags or type, the first one focused. Every change is accepted.
  private static async Task<(MainWindow Window, MainWindowViewModel ViewModel)> ShowResultsAsync(Mock<IScriniumApiClient> apiClient)
  {
    AnswerLists(apiClient);
    AnswerSearchWith(apiClient, PropertiesHit(1, "One", null), PropertiesHit(2, "Two", null), PropertiesHit(3, "Three", null));
    apiClient.Setup(c => c.GetAddableTagsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new AddableTags([FinanceTag, LegalTag], null, CanCreate: true));
    apiClient.Setup(c => c.ChangeTagsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyList<Guid> ids, IReadOnlyList<Guid> add, IReadOnlyList<Guid> remove, CancellationToken _) =>
        ids.Select(id => new BulkTagsResult(id, BulkOutcome.Changed, add, remove, null)).ToList());
    apiClient.Setup(c => c.SetDocumentTypeAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyList<Guid> ids, Guid? _, CancellationToken _) =>
        ids.Select(id => new BulkTypeResult(id, BulkOutcome.Changed, null, null)).ToList());
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    await SignInWithListsAsync(viewModel);
    await WaitForAsync(() => viewModel.Search.Results.Count == 3);
    ClickNearLeft(window, ResultRow(window, 0));
    Dispatcher.UIThread.RunJobs();
    return (window, viewModel);
  }
}