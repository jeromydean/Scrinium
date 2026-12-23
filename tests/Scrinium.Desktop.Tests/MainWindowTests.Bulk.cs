using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// POC-5 slice 5: the result check boxes and selection bar (UI-26), bulk Tag with its result and Undo, creating a tag
// while tagging, and the Processing screen's "These uploads get" strip, driven with real clicks and keys.
public sealed partial class MainWindowTests
{
  [AvaloniaFact]
  public async Task ResultSelectBoxes_ClickShiftClickAndSpace_TickRowsAndTheBarCountsThem()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerLists(apiClient);
    AnswerSearchWith(apiClient, PropertiesHit(1, "One", null), PropertiesHit(2, "Two", null), PropertiesHit(3, "Three", null), PropertiesHit(4, "Four", null));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SignInWithListsAsync(viewModel);
      await WaitForAsync(() => viewModel.Search.Results.Count == 4);
      Assert.False(IsShown(window, "SelectionBar"));

      Click(window, SelectBox(window, 0));
      Assert.True(IsShown(window, "SelectionBar"));
      Assert.Equal("1 selected", Find<TextBlock>(window, "SelectionCountText").Text);
      Assert.True(SelectBox(window, 0).IsChecked);
      Assert.Equal(-1, Find<ListBox>(window, "ResultsList").SelectedIndex);

      ShiftClick(window, SelectBox(window, 2));
      Assert.Equal("3 selected", Find<TextBlock>(window, "SelectionCountText").Text);
      Assert.Equal([true, true, true, false], Enumerable.Range(0, 4).Select(i => SelectBox(window, i).IsChecked == true));

      ClickNearLeft(window, ResultRow(window, 3));
      window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
      window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
      Dispatcher.UIThread.RunJobs();
      Assert.Equal("4 selected", Find<TextBlock>(window, "SelectionCountText").Text);

      Click(window, Find<Button>(window, "ClearSelectionButton"));
      Assert.False(IsShown(window, "SelectionBar"));
      Assert.All(Enumerable.Range(0, 4), i => Assert.NotEqual(true, SelectBox(window, i).IsChecked));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task BulkTag_PartlyRefused_ShowsTheResultTheFailuresAndUndoes()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerLists(apiClient);
    SearchHit lease = PropertiesHit(1, "Lease", ContractType, FinanceTag);
    SearchHit memo = PropertiesHit(2, "Board memo", null);
    AnswerSearchWith(apiClient, lease, memo);
    apiClient.Setup(c => c.ChangeTagsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.Is<IReadOnlyList<Guid>>(a => a.Contains(LegalTag.Id)), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([
        new BulkTagsResult(lease.BundleId, BulkOutcome.Changed, [LegalTag.Id], [], null),
        new BulkTagsResult(memo.BundleId, BulkOutcome.Forbidden, [], [], "You need Write on this document"),
      ]);
    apiClient.Setup(c => c.ChangeTagsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.Is<IReadOnlyList<Guid>>(a => a.Count == 0), It.Is<IReadOnlyList<Guid>>(r => r.Contains(LegalTag.Id)), It.IsAny<CancellationToken>()))
      .ReturnsAsync([new BulkTagsResult(lease.BundleId, BulkOutcome.Changed, [], [LegalTag.Id], null)]);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SignInWithListsAsync(viewModel);
      await WaitForAsync(() => viewModel.Search.Results.Count == 2);
      Click(window, SelectBox(window, 0));
      Click(window, SelectBox(window, 1));

      Click(window, Find<Button>(window, "BulkTagButton"));
      Popup popup = Find<Popup>(window, "BulkTagPopup");
      await WaitForAsync(() => popup.IsOpen && BulkOptionButtons(popup).Count == 2);
      Assert.Contains("on 1 of 2", TextsIn(BulkOptionButton(popup, "Finance")));
      ClickInItsPopup(BulkOptionButton(popup, "Legal"));
      Assert.Contains("add", TextsIn(BulkOptionButton(popup, "Legal")));
      ClickInItsPopup(Find<Button>(window, "BulkTagApply"));
      await WaitForAsync(() => viewModel.Search.Bulk.HasResult);

      Assert.Equal("Tagged 1 document", Find<TextBlock>(window, "BulkResultText").Text);
      Assert.Equal("1 couldn't be changed", Find<Button>(window, "BulkFailuresButton").Content);
      Assert.Contains("Legal", TextsIn(ResultRow(window, 0)));
      Assert.DoesNotContain("Legal", TextsIn(ResultRow(window, 1)));
      string light = ViewCapture.SavePng(window, "selection-bar-result-light");
      window.RequestedThemeVariant = ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, "selection-bar-result-dark");
      window.RequestedThemeVariant = ThemeVariant.Light;

      Click(window, Find<Button>(window, "BulkFailuresButton"));
      Popup failures = Find<Popup>(window, "BulkFailuresPopup");
      await WaitForAsync(() => failures.IsOpen);
      List<string?> listed = TextsIn(Find<ItemsControl>(window, "BulkFailureList"));
      Assert.Contains("Board memo", listed);
      Assert.Contains("You need Write on this document", listed);
      failures.IsOpen = false;

      Click(window, Find<Button>(window, "BulkUndoButton"));
      await WaitForAsync(() => viewModel.Search.Bulk.ResultText == "Undid the change to 1 document");

      apiClient.Verify(c => c.ChangeTagsAsync(It.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { lease.BundleId })), It.Is<IReadOnlyList<Guid>>(a => a.Count == 0), It.Is<IReadOnlyList<Guid>>(r => r.SequenceEqual(new[] { LegalTag.Id })), It.IsAny<CancellationToken>()), Times.Once);
      Assert.DoesNotContain("Legal", TextsIn(ResultRow(window, 0)));
      Assert.All([light, dark], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task BulkTagPicker_NewName_OffersCreateLastAndCreatesTheTagTickedToAdd()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerLists(apiClient);
    AnswerSearchWith(apiClient, PropertiesHit(1, "Lease", null));
    TagSummary intake = new(Guid.NewGuid(), "Intake", "amber", null, false);
    apiClient.Setup(c => c.CreateTagAsync("Intake", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new TagCreated(intake, AlreadyExisted: false));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await SignInWithListsAsync(viewModel);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);
      Click(window, SelectBox(window, 0));
      Click(window, Find<Button>(window, "BulkTagButton"));
      Popup popup = Find<Popup>(window, "BulkTagPopup");
      await WaitForAsync(() => popup.IsOpen);

      TextBox filter = PopupDescendant<TextBox>(popup, "TagPickerFilterBox");
      ClickInItsPopup(filter);
      TopLevel popupRoot = TopLevel.GetTopLevel(filter) ?? throw new InvalidOperationException("The popup isn't shown.");
      popupRoot.KeyTextInput("Intake");
      Dispatcher.UIThread.RunJobs();

      Button create = PopupDescendant<Button>(popup, "TagPickerCreateButton");
      Assert.True(create.IsEffectivelyVisible);
      Assert.Contains("Create \u201CIntake\u201D", TextsIn(create));
      Assert.Empty(BulkOptionButtons(popup));
      ClickInItsPopup(create);
      Assert.True(PopupDescendant<StackPanel>(popup, "TagPickerCreatePanel").IsEffectivelyVisible);
      Assert.Contains(TagPickerViewModel.VisibleToEveryoneNote, TextsIn(PopupDescendant<StackPanel>(popup, "TagPickerCreatePanel")));
      string light = ViewCapture.SavePng(popupRoot, "tag-picker-create-light");
      ClickInItsPopup(PopupDescendant<Button>(popup, "TagPickerConfirmCreate"));
      await WaitForAsync(() => BulkOptionButtons(popup).Any(b => b.DataContext is BulkTagOption { Tag.Name: "Intake" }));

      apiClient.Verify(c => c.CreateTagAsync("Intake", It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
      Assert.True(((BulkTagOption?)BulkOptionButton(popup, "Intake").DataContext)?.Adds);
      Assert.True(new FileInfo(light).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task UploadStrip_TypeAndTagChosen_EveryUploadGetsThemAndItsRowAndTimelineShowThem()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    AnswerLists(apiClient);
    Guid jobId = Guid.NewGuid();
    UploadChoice? sent = null;
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), "Invoice.pdf", "application/pdf", It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .Callback((Stream _, string _, string _, UploadChoice choice, CancellationToken _) => sent = choice)
      .ReturnsAsync(new UploadAccepted(jobId, Guid.NewGuid(), 1));
    apiClient.Setup(c => c.GetUploadStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadStatus(UploadProcessingState.Ready, null));
    UploadEntry entry = UploadEntryOf("Invoice.pdf", "application/pdf", UploadEntry.ReadyState, null, indexed: true) with { JobId = jobId };
    AnswerUploads(apiClient, entry);
    apiClient.Setup(c => c.GetUploadAsync(jobId, It.IsAny<CancellationToken>())).ReturnsAsync(new UploadDetails(entry, []));
    Mock<IFilePicker> picker = new();
    picker.Setup(p => p.PickFilesAsync(It.IsAny<CancellationToken>())).ReturnsAsync([UploadSource("Invoice.pdf")]);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), picker.Object);
    try
    {
      await SignInWithListsAsync(viewModel);
      Click(window, Find<Button>(window, "RailProcessing"));
      Assert.False(IsShown(window, "DropZoneChoiceText"));

      Click(window, Find<Button>(window, "UploadTypeButton"));
      Popup typePopup = Find<Popup>(window, "UploadTypePopup");
      await WaitForAsync(() => typePopup.IsOpen && PopupButtons(typePopup).Any(b => Equals(b.Content, "Invoice")));
      ClickInItsPopup(PopupButtons(typePopup).Single(b => Equals(b.Content, "Invoice")));
      Click(window, Find<Button>(window, "UploadAddTagButton"));
      Popup tagPopup = Find<Popup>(window, "UploadTagPopup");
      await WaitForAsync(() => tagPopup.IsOpen && PopupButtons(tagPopup).Any(b => Equals(b.Content, "Finance")));
      ClickInItsPopup(PopupButtons(tagPopup).Single(b => Equals(b.Content, "Finance")));
      Dispatcher.UIThread.RunJobs();

      Assert.Equal("Uploads get: Invoice \u00B7 Finance", Find<TextBlock>(window, "DropZoneChoiceText").Text);
      Assert.True(IsShown(window, "DropZoneChoiceText"));
      Assert.Equal("Invoice", Find<Button>(window, "UploadTypeButton").Content);

      Click(window, Find<Button>(window, "DropZone"));
      await WaitForAsync(() => !viewModel.Upload.IsUploading && viewModel.Processing.Rows.Count == 1 && viewModel.Processing.Rows[0].HasGiven);
      Click(window, Find<ListBox>(window, "UploadRows").ContainerFromIndex(0) ?? throw new InvalidOperationException("No row."));
      await WaitForAsync(() => IsShown(window, "TimelineGiven"));

      Assert.Equal(InvoiceType.Id, sent?.DocumentTypeId);
      Assert.Equal([FinanceTag.Id], sent?.TagIds ?? []);
      Assert.Contains("Invoice \u00B7 Finance", TextsIn(Find<ListBox>(window, "UploadRows")));
      Assert.Equal("Type: Invoice", Find<TextBlock>(window, "TimelineGivenType").Text);
      Assert.Contains("Finance", TextsIn(Find<ItemsControl>(window, "TimelineGivenTags")));
      Assert.True(IsShown(window, "DropZoneChoiceText"));
      string light = ViewCapture.SavePng(window, "upload-strip-light");
      window.RequestedThemeVariant = ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, "upload-strip-dark");

      Click(window, Find<Button>(window, "UploadChoiceClear"));
      Assert.False(IsShown(window, "DropZoneChoiceText"));
      Assert.All([light, dark], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  private static CheckBox SelectBox(Window window, int index) =>
    ResultRow(window, index).GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "ResultSelectBox");

  // A real click with Shift held.
  private static void ShiftClick(Window window, Control control)
  {
    Dispatcher.UIThread.RunJobs();
    Point center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
      ?? throw new InvalidOperationException("The control is not in the window.");
    window.MouseDown(center, MouseButton.Left, RawInputModifiers.Shift);
    window.MouseUp(center, MouseButton.Left, RawInputModifiers.Shift);
    Dispatcher.UIThread.RunJobs();
  }

  private static List<Button> BulkOptionButtons(Popup popup) =>
    [.. PopupButtons(popup).Where(b => b.Name == "BulkTagOption" && b.IsEffectivelyVisible)];

  private static Button BulkOptionButton(Popup popup, string tagName) =>
    BulkOptionButtons(popup).Single(b => b.DataContext is BulkTagOption option && option.Tag.Name == tagName);

  private static T PopupDescendant<T>(Popup popup, string name)
    where T : Control
  {
    Dispatcher.UIThread.RunJobs();
    return (popup.Child?.GetVisualDescendants() ?? []).OfType<T>().Single(c => c.Name == name);
  }
}