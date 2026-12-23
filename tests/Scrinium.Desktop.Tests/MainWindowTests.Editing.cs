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
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// POC-5 slice 4: editing a document's title, type and tags in the inspector.
public sealed partial class MainWindowTests
{
  private static readonly DateTimeOffset TheirChangeAt = new(2026, 12, 22, 14, 5, 0, TimeSpan.Zero);
  private static readonly Guid ContractTypeId = new("5f1d3c2a-0000-4000-8000-000000000001");
  private static readonly Guid FinanceTagId = new("5f1d3c2a-0000-4000-8000-000000000002");

  [AvaloniaFact]
  public async Task InspectorTitle_F2TypeAndEnter_SavesTheTitleAndShowsSavedWithUndo()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient);
    apiClient.Setup(c => c.UpdateBundlePropertiesAsync(bundleId, 1, It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundlePropertiesSave(new BundleProperties(2, "Harbor lease", null, TheirChangeAt, BundleDetails.CreatedByYou), false));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      TextBox box = Find<TextBox>(window, "InspectorTitleBox");
      Assert.False(box.IsVisible);

      Find<Button>(window, "InspectorEditButton").Focus();
      window.KeyPress(Key.F2, RawInputModifiers.None, PhysicalKey.F2, null);
      await WaitForAsync(() => box.IsVisible && box.IsFocused);
      Assert.Equal("Lease agreement", box.SelectedText);
      window.KeyTextInput("Harbor lease");
      window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
      await WaitForAsync(() => IsShown(window, "TitleSavedNotice"));

      apiClient.Verify(c => c.UpdateBundlePropertiesAsync(
        bundleId, 1, It.Is<BundlePropertiesChange>(p => p.SetsTitle && p.Title == "Harbor lease" && !p.SetsDocumentType), It.IsAny<CancellationToken>()), Times.Once);
      Assert.False(box.IsVisible);
      Assert.Equal("Harbor lease", Find<TextBlock>(window, "InspectorTitleText").Text);
      Assert.True(Find<Button>(window, "TitleUndoButton").IsEffectivelyVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorTitle_Escape_CancelsWithoutSaving()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Click(window, Find<Button>(window, "InspectorEditButton"));
      TextBox box = Find<TextBox>(window, "InspectorTitleBox");
      await WaitForAsync(() => box.IsVisible && box.IsFocused);

      window.KeyTextInput("Something else");
      window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      Dispatcher.UIThread.RunJobs();

      Assert.False(box.IsVisible);
      Assert.Equal("Lease agreement", Find<TextBlock>(window, "InspectorTitleText").Text);
      apiClient.Verify(c => c.UpdateBundlePropertiesAsync(It.IsAny<Guid>(), It.IsAny<long>(), It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()), Times.Never);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorTitleText_Clicked_DoesNotStartEditing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);

      Click(window, Find<TextBlock>(window, "InspectorTitleText"));

      Assert.False(Find<TextBox>(window, "InspectorTitleBox").IsVisible);
      Assert.True(Find<TextBlock>(window, "InspectorTitleText").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorTitle_SomeoneElseSavedFirst_ShowsTheConflictAndKeepTheirsTakesTheirs()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient);
    apiClient.Setup(c => c.UpdateBundlePropertiesAsync(bundleId, 1, It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundlePropertiesSave(new BundleProperties(2, "Signed lease", null, TheirChangeAt, "Sam Example"), true));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      await TypeTitleAndEnterAsync(window, "Harbor lease");
      await WaitForAsync(() => IsShown(window, "ConflictNotice"));

      string? conflict = Find<TextBlock>(window, "ConflictText").Text;
      Assert.NotNull(conflict);
      Assert.StartsWith("Sam Example changed the title to “Signed lease” at ", conflict, StringComparison.Ordinal);
      Assert.True(Find<Button>(window, "UseMineButton").IsEffectivelyVisible);

      Click(window, Find<Button>(window, "KeepTheirsButton"));

      Assert.False(IsShown(window, "ConflictNotice"));
      Assert.False(Find<TextBox>(window, "InspectorTitleBox").IsVisible);
      Assert.Equal("Signed lease", Find<TextBlock>(window, "InspectorTitleText").Text);
      apiClient.Verify(c => c.UpdateBundlePropertiesAsync(It.IsAny<Guid>(), It.IsAny<long>(), It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Inspector_ReadOnlyDocument_DisablesEditingAndF2DoesNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient, canEdit: false);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Button edit = Find<Button>(window, "InspectorEditButton");

      Assert.False(edit.IsEffectivelyEnabled);
      Assert.Equal(DocumentPropertiesViewModel.ReadOnlyReason, ToolTip.GetTip(edit));
      Assert.False(Find<Button>(window, "AddTagButton").IsEffectivelyEnabled);
      Assert.False(Find<Button>(window, "DocumentTypePickerButton").IsEffectivelyEnabled);
      Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "InspectorTagRemove" && b.IsEffectivelyVisible);

      Find<TextBlock>(window, "InspectorTitleText").Focus();
      window.KeyPress(Key.F2, RawInputModifiers.None, PhysicalKey.F2, null);
      Dispatcher.UIThread.RunJobs();

      Assert.False(Find<TextBox>(window, "InspectorTitleBox").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorTypePicker_ChoiceClicked_SavesTheType()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient);
    Guid invoiceId = Guid.NewGuid();
    apiClient.Setup(c => c.GetDocumentTypesAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>(
      [new DocumentTypeSummary(invoiceId, "Invoice", null, false), new DocumentTypeSummary(ContractTypeId, "Contract", null, false)], null));
    apiClient.Setup(c => c.UpdateBundlePropertiesAsync(bundleId, 1, It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundlePropertiesSave(new BundleProperties(2, "Lease agreement", new BundleDocumentType(invoiceId, "Invoice", false), TheirChangeAt, BundleDetails.CreatedByYou), false));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Assert.Equal("Contract", Find<TextBlock>(window, "DocumentTypeText").Text);

      Click(window, Find<Button>(window, "DocumentTypePickerButton"));
      Popup popup = Find<Popup>(window, "DocumentTypePopup");
      await WaitForAsync(() => popup.IsOpen && PopupButtons(popup).Any(b => Equals(b.Content, "Invoice")));
      ClickInItsPopup(PopupButtons(popup).Single(b => Equals(b.Content, "Invoice")));
      await WaitForAsync(() => IsShown(window, "TypeSavedNotice"));

      Assert.False(popup.IsOpen);
      Assert.Equal("Invoice", Find<TextBlock>(window, "DocumentTypeText").Text);
      apiClient.Verify(c => c.UpdateBundlePropertiesAsync(
        bundleId, 1, It.Is<BundlePropertiesChange>(p => p.SetsDocumentType && p.DocumentTypeId == invoiceId && !p.SetsTitle), It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorTags_AddFromThePickerAndRemove_CallsTheApiAndUpdatesTheChips()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient);
    Guid urgentId = Guid.NewGuid();
    apiClient.Setup(c => c.GetAddableTagsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new AddableTags([new TagSummary(urgentId, "Urgent", "red", null, false)], null));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Assert.Equal(["Finance"], TagChipNames(window));

      Click(window, Find<Button>(window, "AddTagButton"));
      Popup popup = Find<Popup>(window, "AddTagPopup");
      await WaitForAsync(() => popup.IsOpen && PopupButtons(popup).Any(b => Equals(b.Content, "Urgent")));
      ClickInItsPopup(PopupButtons(popup).Single(b => Equals(b.Content, "Urgent")));
      await WaitForAsync(() => TagChipNames(window).Count == 2);

      apiClient.Verify(c => c.AddBundleTagAsync(bundleId, urgentId, It.IsAny<CancellationToken>()), Times.Once);
      Assert.Equal(["Finance", "Urgent"], TagChipNames(window));
      Assert.True(IsShown(window, "TagsSavedNotice"));

      Button remove = window.GetVisualDescendants().OfType<Button>()
        .First(b => b.Name == "InspectorTagRemove" && b.IsEffectivelyVisible && b.DataContext is PropertyTagItem { Chip.Name: "Finance" });
      Click(window, remove);
      await WaitForAsync(() => TagChipNames(window).Count == 1);

      apiClient.Verify(c => c.RemoveBundleTagAsync(bundleId, FinanceTagId, It.IsAny<CancellationToken>()), Times.Once);
      Assert.Equal(["Urgent"], TagChipNames(window));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorTagChip_Clicked_ShowsSearchFilteredByTheTag()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient);
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);

      Click(window, window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "InspectorTagChip" && b.IsEffectivelyVisible));
      await WaitForAsync(() => viewModel.PendingTagSearch is { IsCompleted: true } && viewModel.Documents.IsSearchActive);

      Assert.Contains("Tag: Finance", viewModel.Search.FilterChips.Select(c => c.Text));
      apiClient.Verify(c => c.SearchAsync(
        It.IsAny<string>(), It.Is<SearchFilters>(f => f.TagIds.Contains(FinanceTagId)), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorEditing_TitleBoxAndConflict_SavesLightAndDarkScreenshots()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerEditableInspector(apiClient);
    apiClient.Setup(c => c.UpdateBundlePropertiesAsync(bundleId, 1, It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundlePropertiesSave(new BundleProperties(2, "Signed lease", null, TheirChangeAt, "Sam Example"), true));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Click(window, Find<Button>(window, "InspectorEditButton"));
      TextBox box = Find<TextBox>(window, "InspectorTitleBox");
      await WaitForAsync(() => box.IsVisible && box.IsFocused);
      window.KeyTextInput("Harbor lease");
      string editing = ViewCapture.SavePng(window, "inspector-editing-light");
      window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
      await WaitForAsync(() => IsShown(window, "ConflictNotice"));

      string light = ViewCapture.SavePng(window, "inspector-conflict-light");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, "inspector-conflict-dark");

      Assert.All([editing, light, dark], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  // Starts editing with the pencil, replaces the selected title and presses Enter.
  private static async Task TypeTitleAndEnterAsync(Window window, string title)
  {
    Click(window, Find<Button>(window, "InspectorEditButton"));
    TextBox box = Find<TextBox>(window, "InspectorTitleBox");
    await WaitForAsync(() => box.IsVisible && box.IsFocused);
    window.KeyTextInput(title);
    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
  }

  // AnswerInspector's bundle with a type, one tag and the right to change them (or not).
  private static (Guid BundleId, Guid ChildId) AnswerEditableInspector(Mock<IScriniumApiClient> apiClient, bool canEdit = true)
  {
    (Guid bundleId, Guid childId) = AnswerInspector(apiClient);
    apiClient.Setup(c => c.GetBundleDetailsAsync(bundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleDetails(
      bundleId, 10423, "Lease agreement", "Lease agreement", new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero), BundleDetails.CreatedByYou, 2,
      [new BundleFile(Guid.NewGuid(), "Lease.pdf", "application/pdf", 2048, 2)], new PageTextCounts(1, 1, 0), new AccessSummary(1, 1, 2, 0),
      Title: "Lease agreement",
      DocumentType: new BundleDocumentType(ContractTypeId, "Contract", false),
      Tags: [new BundleTag(FinanceTagId, "Finance", "teal", false, CanRemove: canEdit)],
      CanEdit: canEdit));
    apiClient.Setup(c => c.GetAddableTagsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new AddableTags([], canEdit ? AddableTags.AllApplied : AddableTags.NotAllowed));
    return (bundleId, childId);
  }

  private static List<Button> PopupButtons(Popup popup)
  {
    Dispatcher.UIThread.RunJobs();
    return [.. (popup.Child?.GetVisualDescendants() ?? []).OfType<Button>()];
  }

  private static List<string> TagChipNames(Window window)
  {
    Dispatcher.UIThread.RunJobs();
    return [.. window.GetVisualDescendants().OfType<Button>()
      .Where(b => b.Name == "InspectorTagChip" && b.IsEffectivelyVisible)
      .Select(b => b.DataContext)
      .OfType<PropertyTagItem>()
      .Select(t => t.Chip.Name)];
  }
}