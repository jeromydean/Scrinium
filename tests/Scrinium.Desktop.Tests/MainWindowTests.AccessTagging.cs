using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Material.Icons.Avalonia;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// POC-5b slice 5: Access tags on the desktop: shield chips, the "what changes" notice (Esc cancels, Enter confirms),
// the access section's rows by source and the "Routed to me" toggle.
public sealed partial class MainWindowTests
{
  private static readonly Guid CodingTagId = new("5f1d3c2a-0000-4000-8000-0000000000c1");
  private static readonly Guid EngineeringGroupId = new("5f1d3c2a-0000-4000-8000-0000000000e1");

  [AvaloniaFact]
  public void AccessTagNoticePanel_LongHeading_WrapsInsideThePanel()
  {
    AccessTagNoticeViewModel notice = new();
    _ = notice.AskAsync("live-access-0123456789ab-with-a-long-name", add: true, [new AccessTagEffectLine("gets", "Engineering gets Write while this tag is on", false, "Engineering", "write", 1)]);
    Window window = new() { Width = 400, Height = 300, Content = new AccessTagNoticePanel { DataContext = notice } };
    window.Show();
    try
    {
      Dispatcher.UIThread.RunJobs();
      Border panel = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "AccessTagNotice");
      TextBlock heading = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "AccessTagNoticeHeading");
      Point right = heading.TranslatePoint(new Point(heading.Bounds.Width, 0), panel) ?? throw new InvalidOperationException("The heading isn't in the panel.");

      Assert.True(right.X <= panel.Bounds.Width, $"The heading ends at {right.X}, past the panel's {panel.Bounds.Width}.");
      Assert.True(heading.Bounds.Height > heading.FontSize * 2, "The long heading wraps onto a second line.");
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorAccessTag_RemoveWithEscThenEnter_NoticeCancelsThenConfirms()
  {
    Mock<IScriniumApiClient> apiClient = new();
    Guid bundleId = AnswerAccessTaggedInspector(apiClient);
    apiClient.Setup(c => c.GetTagEffectAsync(bundleId, CodingTagId, false, It.IsAny<CancellationToken>())).ReturnsAsync(
    [
      new AccessTagEffectLine("loses", "Engineering loses Write", false, "Engineering", "write", 1),
      new AccessTagEffectLine("keeps", "Engineering keeps Read", false, "Engineering", "read", 1),
      new AccessTagEffectLine("caller_loses", "You will lose Write on this document", true, null, "write", 1),
    ]);
    apiClient.Setup(c => c.RemoveBundleTagAsync(bundleId, CodingTagId, It.IsAny<CancellationToken>())).ReturnsAsync(new TagRemoval(AccessLevels.Manage, true));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      MaterialIcon shield = window.GetVisualDescendants().OfType<MaterialIcon>().Single(i => i.Name == "InspectorTagShield" && i.IsEffectivelyVisible);
      Assert.Equal("Access tag", Avalonia.Automation.AutomationProperties.GetName(shield));
      string chipsLight = ViewCapture.SavePng(window, "access-tag-chip-light");

      Popup notice = Find<Popup>(window, "AccessTagNoticePopup");
      Click(window, AccessTagRemoveButton(window));
      await WaitForAsync(() => notice.IsOpen);
      Button confirm = PopupDescendant<Button>(notice, "AccessTagNoticeConfirm");
      await WaitForAsync(() => confirm.IsFocused);
      Assert.Equal(
        ["You will lose Write on this document", "Engineering loses Write", "Engineering keeps Read"],
        PopupDescendants<TextBlock>(notice, "AccessTagNoticeLine").Select(t => t.Text));
      Assert.Equal("Remove tag", confirm.Content);
      TopLevel popupRoot = TopLevel.GetTopLevel(confirm) ?? throw new InvalidOperationException("The notice isn't shown.");
      string noticeLight = ViewCapture.SavePng(popupRoot, "access-tag-notice-light");
      window.RequestedThemeVariant = ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string noticeDark = ViewCapture.SavePng(popupRoot, "access-tag-notice-dark");
      string chipsDark = ViewCapture.SavePng(window, "access-tag-chip-dark");
      window.RequestedThemeVariant = ThemeVariant.Light;

      popupRoot.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      await WaitForAsync(() => !notice.IsOpen);
      apiClient.Verify(c => c.RemoveBundleTagAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
      Assert.Equal(["Coding"], TagChipNames(window));

      Click(window, AccessTagRemoveButton(window));
      await WaitForAsync(() => notice.IsOpen);
      confirm = PopupDescendant<Button>(notice, "AccessTagNoticeConfirm");
      await WaitForAsync(() => confirm.IsFocused);
      popupRoot = TopLevel.GetTopLevel(confirm) ?? throw new InvalidOperationException("The notice isn't shown.");
      popupRoot.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
      await WaitForAsync(() => TagChipNames(window).Count == 0);

      apiClient.Verify(c => c.RemoveBundleTagAsync(bundleId, CodingTagId, It.IsAny<CancellationToken>()), Times.Once);
      Assert.True(Find<Button>(window, "TagsUndoButton").IsEffectivelyVisible);
      Assert.All([chipsLight, chipsDark, noticeLight, noticeDark], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorAccessTag_RemovedWithoutUndo_HidesUndo()
  {
    Mock<IScriniumApiClient> apiClient = new();
    Guid bundleId = AnswerAccessTaggedInspector(apiClient);
    apiClient.Setup(c => c.GetTagEffectAsync(bundleId, CodingTagId, false, It.IsAny<CancellationToken>()))
      .ReturnsAsync([new AccessTagEffectLine("loses", "Engineering loses Write", false, "Engineering", "write", 1)]);
    apiClient.Setup(c => c.RemoveBundleTagAsync(bundleId, CodingTagId, It.IsAny<CancellationToken>())).ReturnsAsync(new TagRemoval(AccessLevels.Manage, false));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Popup notice = Find<Popup>(window, "AccessTagNoticePopup");
      Click(window, AccessTagRemoveButton(window));
      await WaitForAsync(() => notice.IsOpen);

      ClickInItsPopup(PopupDescendant<Button>(notice, "AccessTagNoticeConfirm"));
      await WaitForAsync(() => IsShown(window, "TagsSavedNotice"));

      Assert.False(Find<Button>(window, "TagsUndoButton").IsEffectivelyVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorAccessList_TagAndHandOffRows_TagRowIsReadOnlyAndScreenshotsSaved()
  {
    Mock<IScriniumApiClient> apiClient = new();
    BundleAccessEntry owner = new(Guid.NewGuid(), BundleAccessEntry.UserKind, "Ada Admin", AccessLevels.Manage, BundleAccessEntry.PersonSource, DateTimeOffset.UnixEpoch, Guid.NewGuid());
    BundleAccessEntry fromTag = new(EngineeringGroupId, BundleAccessEntry.GroupKind, "Engineering", AccessLevels.Write, BundleAccessEntry.TagGrantSource, DateTimeOffset.UnixEpoch, Guid.NewGuid(), CodingTagId, "Coding", Editable: false);
    BundleAccessEntry handOff = new(Guid.NewGuid(), BundleAccessEntry.GroupKind, "Finance", AccessLevels.Read, BundleAccessEntry.TagHandOffSource, DateTimeOffset.UnixEpoch, Guid.NewGuid(), CodingTagId, "Coding");
    Guid bundleId = AnswerAccessInspector(apiClient, owner, fromTag, handOff);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Click(window, Find<Button>(window, "InspectorTabAccess"));
      await WaitForAsync(() => RemoveButtons(window).Count == 3);

      List<Button> removes = RemoveButtons(window);
      Assert.False(removes[1].IsEnabled);
      Assert.True(removes[2].IsEnabled);
      List<ComboBox> levels = LevelBoxes(window);
      Assert.False(levels[1].IsEnabled);
      Assert.False(levels[2].IsEnabled);
      List<string?> texts = TextsIn(Find<ItemsControl>(window, "AccessEntriesList"));
      Assert.Contains("from tag Coding", texts);
      Assert.Contains("kept after hand-off from Coding", texts);
      Assert.Contains(window.GetVisualDescendants().OfType<MaterialIcon>(), i => i.Name == "AccessEntryTagShield" && i.IsEffectivelyVisible);

      string light = ViewCapture.SavePng(window, "inspector-access-tag-rows-light");
      window.RequestedThemeVariant = ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, "inspector-access-tag-rows-dark");

      Assert.All([light, dark], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task RoutedToMeToggle_NoRoutedTag_IsDisabledWithTheReason()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    AnswerLists(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), openFilters: true);
    try
    {
      await SignInWithListsAsync(viewModel);

      ToggleSwitch toggle = Find<ToggleSwitch>(window, "RoutedToMeToggle");

      Assert.False(toggle.IsEnabled);
      Assert.Equal(SearchFiltersViewModel.NoRoutedTagsText, ToolTip.GetTip(toggle));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task RoutedToMeToggle_RoutedTagClicked_SearchesRoutedToMe()
  {
    FakeTimeProvider clock = LocalClock();
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    AnswerLists(apiClient);
    apiClient.Setup(c => c.GetAccessTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<AccessTagSummary>(
      [new AccessTagSummary(CodingTagId, "Coding", "teal", null, [new AccessTagGrant(EngineeringGroupId, "Engineering", "write", true)], false, true)],
      "a"));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), searchClock: clock, openFilters: true);
    try
    {
      await SignInWithListsAsync(viewModel);
      ToggleSwitch toggle = Find<ToggleSwitch>(window, "RoutedToMeToggle");
      await WaitForAsync(() => toggle.IsEnabled);
      string light = ViewCapture.SavePng(window, "routed-to-me-light");

      Click(window, toggle);
      clock.Advance(SearchViewModel.FilterDebounce);
      await viewModel.Search.PendingFilterApply;

      await WaitForAsync(() => apiClient.Invocations.Any(i => i.Method.Name == nameof(IScriniumApiClient.SearchAsync) && i.Arguments[1] is SearchFilters { RoutedToMe: true }));
      Assert.True(viewModel.Search.Filters.RoutedToMe);
      Assert.True(new FileInfo(light).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  private static Button AccessTagRemoveButton(Window window)
  {
    Dispatcher.UIThread.RunJobs();
    return window.GetVisualDescendants().OfType<Button>()
      .First(b => b.Name == "InspectorTagRemove" && b.IsEffectivelyVisible && b.DataContext is PropertyTagItem { IsAccess: true });
  }

  private static List<T> PopupDescendants<T>(Popup popup, string name)
    where T : Control
  {
    Dispatcher.UIThread.RunJobs();
    return [.. (popup.Child?.GetVisualDescendants() ?? []).OfType<T>().Where(c => c.Name == name)];
  }

  private static Guid AnswerAccessTaggedInspector(Mock<IScriniumApiClient> apiClient)
  {
    (Guid bundleId, _) = AnswerInspector(apiClient);
    apiClient.Setup(c => c.GetBundleDetailsAsync(bundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleDetails(
      bundleId, 10423, "Lease agreement", "Lease agreement", new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero), BundleDetails.CreatedByYou, 2,
      [new BundleFile(Guid.NewGuid(), "Lease.pdf", "application/pdf", 2048, 2)], new PageTextCounts(1, 1, 0), new AccessSummary(1, 1, 0, 0),
      Title: "Lease agreement",
      Tags: [new BundleTag(CodingTagId, "Coding", "teal", false, CanRemove: true, TagKinds.Access)],
      CanEdit: true));
    apiClient.Setup(c => c.GetAddableTagsAsync(bundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new AddableTags([], AddableTags.AllApplied));
    apiClient.Setup(c => c.GetAccessTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<AccessTagSummary>(
      [new AccessTagSummary(CodingTagId, "Coding", "teal", null, [new AccessTagGrant(EngineeringGroupId, "Engineering", "write", true)], false, true)],
      "a"));
    return bundleId;
  }
}