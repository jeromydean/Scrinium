using Avalonia.Controls;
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

// SEC-1: the inspector's access list for people with Manage, driven with real clicks and keys.
public sealed partial class MainWindowTests
{
  private static readonly Guid AccessOwner = Guid.Parse("a11ce000-0000-4000-8000-000000000001");
  private static readonly Guid AccessStaff = Guid.Parse("57aff000-0000-4000-8000-000000000004");
  private static readonly Guid AccessColleague = Guid.Parse("b0b00000-0000-4000-8000-000000000002");

  private static readonly BundleAccessEntry OwnerEntry = new(AccessOwner, BundleAccessEntry.UserKind, "Ada", AccessLevels.Manage, BundleAccessEntry.UploadDefaultSource, DateTimeOffset.UnixEpoch);
  private static readonly BundleAccessEntry StaffEntry = new(AccessStaff, BundleAccessEntry.GroupKind, "Staff", AccessLevels.Read, BundleAccessEntry.UploadDefaultSource, DateTimeOffset.UnixEpoch);

  [AvaloniaFact]
  public async Task InspectorAccessList_ManagerOpensAccess_ShowsEntriesAndTheLastManageCannotBeRemoved()
  {
    Mock<IScriniumApiClient> apiClient = new();
    Guid bundleId = AnswerAccessInspector(apiClient, OwnerEntry, StaffEntry);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);

      Click(window, Find<Button>(window, "InspectorTabAccess"));
      await WaitForAsync(() => RemoveButtons(window).Count == 2);

      Assert.True(IsShown(window, "AccessListSection"));
      List<string?> texts = TextsIn(Find<ItemsControl>(window, "AccessEntriesList"));
      Assert.Contains("Ada", texts);
      Assert.Contains("Staff", texts);
      Assert.Contains("Upload default", texts);
      List<Button> remove = RemoveButtons(window);
      Assert.False(remove[0].IsEffectivelyEnabled);
      Assert.Equal(AccessEntryItem.LastManageTip, ToolTip.GetTip((Control)(remove[0].GetVisualParent() ?? remove[0])));
      Assert.True(remove[1].IsEffectivelyEnabled);
      Assert.Equal(["Manage", "Read"], LevelBoxes(window).Select(b => (b.SelectedItem as ComboBoxItem)?.Content as string));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorAccessList_RemoveClicked_SendsTheRemovalAndShowsTheAnswerAndItsSummary()
  {
    Mock<IScriniumApiClient> apiClient = new();
    Guid bundleId = AnswerAccessInspector(apiClient, OwnerEntry, StaffEntry);
    apiClient.Setup(c => c.UpdateBundleAccessAsync(bundleId, It.IsAny<IReadOnlyList<AccessChange>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleAccess([OwnerEntry]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Click(window, Find<Button>(window, "InspectorTabAccess"));
      await WaitForAsync(() => RemoveButtons(window).Count == 2);

      Click(window, RemoveButtons(window)[1]);
      await WaitForAsync(() => RemoveButtons(window).Count == 1);

      Assert.Equal("Shared with 1 person", Find<TextBlock>(window, "AccessSentenceText").Text);

      apiClient.Verify(c => c.UpdateBundleAccessAsync(
        bundleId,
        It.Is<IReadOnlyList<AccessChange>>(e => e.SequenceEqual(new[] { new AccessChange(AccessOwner, AccessLevels.Manage) })),
        It.Is<IReadOnlyList<Guid>>(r => r.SequenceEqual(new[] { AccessStaff })),
        It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorAccessList_SearchTypedAndAddClicked_GivesTheColleagueRead()
  {
    Mock<IScriniumApiClient> apiClient = new();
    Guid bundleId = AnswerAccessInspector(apiClient, OwnerEntry);
    apiClient.Setup(c => c.SearchPrincipalsAsync("bo", It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([new PrincipalSummary(AccessColleague, BundleAccessEntry.UserKind, "Bo")]);
    BundleAccessEntry colleagueRead = new(AccessColleague, BundleAccessEntry.UserKind, "Bo", AccessLevels.Read, BundleAccessEntry.PersonSource, DateTimeOffset.UnixEpoch);
    apiClient.Setup(c => c.UpdateBundleAccessAsync(bundleId, It.IsAny<IReadOnlyList<AccessChange>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleAccess([OwnerEntry, colleagueRead]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Click(window, Find<Button>(window, "InspectorTabAccess"));
      await WaitForAsync(() => RemoveButtons(window).Count == 1);

      TypeInto(window, Find<TextBox>(window, "AccessSearchBox"), "bo");
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      await WaitForAsync(() => AddButtons(window).Count == 1);
      Assert.Contains("Bo", TextsIn(Find<ItemsControl>(window, "AccessSearchResultsList")));

      Click(window, AddButtons(window)[0]);
      await WaitForAsync(() => RemoveButtons(window).Count == 2);

      apiClient.Verify(c => c.UpdateBundleAccessAsync(
        bundleId,
        It.Is<IReadOnlyList<AccessChange>>(e => e.SequenceEqual(new[] { new AccessChange(AccessOwner, AccessLevels.Manage), new AccessChange(AccessColleague, AccessLevels.Read) })),
        It.IsAny<IReadOnlyList<Guid>>(),
        It.IsAny<CancellationToken>()), Times.Once);
      Assert.Empty(AddButtons(window));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorAccessList_LevelPickedWithTheKeyboard_SendsTheNewLevel()
  {
    Mock<IScriniumApiClient> apiClient = new();
    Guid bundleId = AnswerAccessInspector(apiClient, OwnerEntry, StaffEntry);
    apiClient.Setup(c => c.UpdateBundleAccessAsync(bundleId, It.IsAny<IReadOnlyList<AccessChange>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleAccess([OwnerEntry, StaffEntry with { Level = AccessLevels.Write, Source = BundleAccessEntry.PersonSource }]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Click(window, Find<Button>(window, "InspectorTabAccess"));
      await WaitForAsync(() => LevelBoxes(window).Count == 2);

      ComboBox staffLevel = LevelBoxes(window)[1];
      staffLevel.Focus();
      PressKey(window, Key.Down, PhysicalKey.ArrowDown);

      await WaitForAsync(() => apiClient.Invocations.Any(i => i.Method.Name == nameof(IScriniumApiClient.UpdateBundleAccessAsync)));
      apiClient.Verify(c => c.UpdateBundleAccessAsync(
        bundleId,
        It.Is<IReadOnlyList<AccessChange>>(e => e.SequenceEqual(new[] { new AccessChange(AccessOwner, AccessLevels.Manage), new AccessChange(AccessStaff, AccessLevels.Write) })),
        It.IsAny<IReadOnlyList<Guid>>(),
        It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorAccessList_SomeoneWithoutManage_SeesOnlyTheSummary()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);

      Click(window, Find<Button>(window, "InspectorTabAccess"));

      Assert.True(IsShown(window, "AccessSentenceText"));
      Assert.False(IsShown(window, "AccessListSection"));
      apiClient.Verify(c => c.GetBundleAccessAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task InspectorAccessList_Open_SavesLightAndDarkScreenshots()
  {
    Mock<IScriniumApiClient> apiClient = new();
    Guid bundleId = AnswerAccessInspector(apiClient, OwnerEntry, StaffEntry);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Click(window, Find<Button>(window, "InspectorTabAccess"));
      await WaitForAsync(() => RemoveButtons(window).Count == 2);

      string light = ViewCapture.SavePng(window, "inspector-access-light");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string dark = ViewCapture.SavePng(window, "inspector-access-dark");

      Assert.All([light, dark], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  // The inspector's bundle, with Manage for the user and these entries.
  private static Guid AnswerAccessInspector(Mock<IScriniumApiClient> apiClient, params BundleAccessEntry[] entries)
  {
    (Guid bundleId, _) = AnswerInspector(apiClient);
    apiClient.Setup(c => c.GetBundleDetailsAsync(bundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleDetails(
      bundleId, 10423, "Lease agreement", "Lease agreement", new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero), BundleDetails.CreatedByYou, 2,
      [new BundleFile(Guid.NewGuid(), "Lease.pdf", "application/pdf", 2048, 2)], new PageTextCounts(1, 1, 0), new AccessSummary(1, 1, 0, 0), CanManageAccess: true));
    apiClient.Setup(c => c.GetBundleAccessAsync(bundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleAccess(entries));
    return bundleId;
  }

  private static List<Button> RemoveButtons(Window window) =>
    Find<ItemsControl>(window, "AccessEntriesList").GetVisualDescendants().OfType<Button>().Where(b => b.Name == "AccessEntryRemoveButton").ToList();

  private static List<ComboBox> LevelBoxes(Window window) =>
    Find<ItemsControl>(window, "AccessEntriesList").GetVisualDescendants().OfType<ComboBox>().Where(b => b.Name == "AccessEntryLevel").ToList();

  private static List<Button> AddButtons(Window window) =>
    Find<ItemsControl>(window, "AccessSearchResultsList").GetVisualDescendants().OfType<Button>().Where(b => b.Name == "AccessAddButton").ToList();
}