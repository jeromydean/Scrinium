using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// POC-5b slice 2: Settings → Access tags for an Access administrator (access-tags.manage): the list, the side panel
// with grants and delegation, the impact confirmation and the routing map.
public sealed partial class MainWindowTests
{
  private static readonly GroupRef CodingGroup = new(Guid.NewGuid(), "Coding");
  private static readonly GroupRef BillingGroup = new(Guid.NewGuid(), "Billing");
  private static readonly AdminAccessTag CodingTag = new(
    Guid.NewGuid(), "Coding review", "teal", "Charts to code", false,
    [new AccessTagGrant(CodingGroup.Id, CodingGroup.Name, "write", true)], [BillingGroup], [CodingGroup], 500, 20, ListCreated, "admin");
  private static readonly AdminAccessTag BillingTag = new(
    Guid.NewGuid(), "Billing hold", "amber", null, false,
    [new AccessTagGrant(BillingGroup.Id, BillingGroup.Name, "read", false)], [], [], 0, 0, ListCreated, "admin");

  [AvaloniaFact]
  public async Task RailAdmin_AccessTagsManageOnly_OpensAccessTagsWithTheOtherPagesDisabled()
  {
    Mock<IScriniumApiClient> apiClient = AccessTagAdminApi(UserProfile.AccessTagsManage);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.CanUseAdmin);
      Assert.True(Find<Button>(window, "RailSettings").IsEffectivelyVisible);

      Click(window, Find<Button>(window, "RailSettings"));
      await WaitForAsync(() => Find<ItemsControl>(window, "AccessTagRows").ItemCount == 2);

      Assert.True(Find<Control>(window, "AccessTagsPage").IsVisible);
      Assert.Contains("selected", Find<Button>(window, "NavAccessTags").Classes);
      Button tags = Find<Button>(window, "NavTags");
      Assert.False(tags.IsEffectivelyEnabled);
      Assert.Equal(SettingsViewModel.NeedsMetadataManage, ToolTip.GetTip(tags));
      Assert.False(Find<Button>(window, "NavSystemStatus").IsEffectivelyEnabled);
      List<string?> row = TextsIn(AccessTagRowButton(window, "Coding review"));
      Assert.Contains("Coding · Write · keeps Read", row);
      Assert.Contains("Billing", row);
      Assert.Contains("Updating 20", row);
      Assert.Contains(AccessTagRow.OnlyManageText, TextsIn(AccessTagRowButton(window, "Billing hold")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SettingsNav_MetadataManageOnly_AccessTagsDisabledWithTheRoleItNeeds()
  {
    Mock<IScriniumApiClient> apiClient = ListAdminApi(UserProfile.MetadataManage);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenTagsAsync(window, viewModel);

      Button entry = Find<Button>(window, "NavAccessTags");
      Assert.False(entry.IsEffectivelyEnabled);
      Assert.Equal(SettingsViewModel.NeedsAccessTagsManage, ToolTip.GetTip(entry));
      Assert.True(ToolTip.GetShowOnDisabled(entry));
      apiClient.Verify(c => c.GetAdminAccessTagsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task AccessTagsPage_NewTagWithAGrantFromTheGroupSearch_CreatesIt()
  {
    Mock<IScriniumApiClient> apiClient = AccessTagAdminApi(UserProfile.AccessTagsManage);
    PrincipalSummary payroll = new(Guid.NewGuid(), BundleAccessEntry.GroupKind, "Payroll");
    apiClient.Setup(c => c.SearchGroupsAsync("pay", It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([payroll]);
    apiClient.Setup(c => c.CreateAccessTagAsync(It.IsAny<AccessTagCreate>(), It.IsAny<CancellationToken>())).ReturnsAsync(BillingTag);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenAccessTagsAsync(window, viewModel);

      Click(window, Find<Button>(window, "NewAccessTagButton"));
      Assert.Equal("New Access tag", Find<TextBlock>(window, "AccessTagEditorTitle").Text);
      Assert.True(Find<TextBlock>(window, "AccessTagNoAdders").IsVisible);
      TypeInto(window, Find<TextBox>(window, "AccessTagNameBox"), "Payroll run");
      TypeInto(window, Find<TextBox>(window, "AccessTagGroupSearchBox"), "pay");
      Click(window, Find<Button>(window, "AccessTagGroupSearchButton"));
      await WaitForAsync(() => Find<ItemsControl>(window, "AccessTagGroupResults").ItemCount == 1);
      Click(window, Named<Button>(window, "AccessTagGrantGroupButton"));
      Click(window, Named<Button>(window, "AccessTagAdderGroupButton"));
      Dispatcher.UIThread.RunJobs();
      Assert.False(Find<TextBlock>(window, "AccessTagNoAdders").IsVisible);
      Click(window, Find<Button>(window, "AccessTagSaveButton"));
      await WaitForAsync(() => !Find<Control>(window, "AccessTagEditor").IsVisible);

      apiClient.Verify(c => c.CreateAccessTagAsync(
        It.Is<AccessTagCreate>(t => t.Name == "Payroll run" && t.Grants.Single() == new AccessTagGrantChange(payroll.Id, "write", false) && t.AddedBy.Single() == payroll.Id && t.RemovedBy.Count == 0),
        It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task AccessTagsPage_GrantChangeOnAUsedTag_AsksWithTheImpactBeforeSaving()
  {
    Mock<IScriniumApiClient> apiClient = AccessTagAdminApi(UserProfile.AccessTagsManage);
    apiClient.Setup(c => c.GetAccessTagImpactAsync(CodingTag.Id, It.IsAny<CancellationToken>())).ReturnsAsync(500);
    apiClient.Setup(c => c.ReplaceAccessTagGrantsAsync(CodingTag.Id, It.IsAny<IReadOnlyList<AccessTagGrantChange>>(), It.IsAny<CancellationToken>())).ReturnsAsync(CodingTag);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenAccessTagsAsync(window, viewModel);

      Click(window, AccessTagRowButton(window, "Coding review"));
      Click(window, Named<CheckBox>(window, "AccessTagGrantKeepRead"));
      Click(window, Find<Button>(window, "AccessTagSaveButton"));
      await WaitForAsync(() => Find<Control>(window, "AccessTagImpact").IsVisible);

      Assert.Equal(AccessTagListViewModel.ImpactTextFor(500), Find<TextBlock>(window, "AccessTagImpactText").Text);
      apiClient.Verify(c => c.ReplaceAccessTagGrantsAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<AccessTagGrantChange>>(), It.IsAny<CancellationToken>()), Times.Never);

      Click(window, Find<Button>(window, "AccessTagImpactConfirmButton"));
      await WaitForAsync(() => !Find<Control>(window, "AccessTagEditor").IsVisible);

      apiClient.Verify(c => c.ReplaceAccessTagGrantsAsync(CodingTag.Id, It.Is<IReadOnlyList<AccessTagGrantChange>>(g => g.Single() == new AccessTagGrantChange(CodingGroup.Id, "write", false)), It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task AccessTagsPage_RoutingMapClicked_ShowsEachCellWithText()
  {
    Mock<IScriniumApiClient> apiClient = AccessTagAdminApi(UserProfile.AccessTagsManage);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenAccessTagsAsync(window, viewModel);

      Click(window, Find<Button>(window, "AccessTagMapViewButton"));
      Dispatcher.UIThread.RunJobs();

      Assert.True(Find<Control>(window, "RoutingMap").IsVisible);
      Assert.False(Find<Control>(window, "AccessTagRows").IsEffectivelyVisible);
      List<string> names = Find<ItemsControl>(window, "RoutingMapRows").GetVisualDescendants().OfType<Border>()
        .Where(b => b.Name == "RoutingMapCell").Select(b => Avalonia.Automation.AutomationProperties.GetName(b) ?? string.Empty).ToList();
      Assert.Equal(["Coding review: removes, gets Write, keeps Read", "Billing hold: nothing", "Coding review: adds", "Billing hold: gets Read"], names);
      List<string?> texts = TextsIn(Find<ItemsControl>(window, "RoutingMapRows"));
      Assert.Contains("gets Write, keeps Read", texts);
      Assert.Contains("adds", texts);
      Assert.Contains("removes", texts);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task AccessTagsPage_ListPanelAndMap_SaveLightAndDarkScreenshots()
  {
    Mock<IScriniumApiClient> apiClient = AccessTagAdminApi(UserProfile.AccessTagsManage);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    window.Width = 1440;
    window.Height = 900;
    try
    {
      await OpenAccessTagsAsync(window, viewModel);
      Click(window, AccessTagRowButton(window, "Coding review"));
      Dispatcher.UIThread.RunJobs();

      string listLight = ViewCapture.SavePng(window, "settings-access-tags-light");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string listDark = ViewCapture.SavePng(window, "settings-access-tags-dark");

      Click(window, Find<Button>(window, "AccessTagCancelButton"));
      Click(window, Find<Button>(window, "AccessTagMapViewButton"));
      Dispatcher.UIThread.RunJobs();
      string mapDark = ViewCapture.SavePng(window, "settings-access-tags-map-dark");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
      Dispatcher.UIThread.RunJobs();
      string mapLight = ViewCapture.SavePng(window, "settings-access-tags-map-light");

      Assert.All([listLight, listDark, mapDark, mapLight], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  private static async Task OpenAccessTagsAsync(MainWindow window, MainWindowViewModel viewModel)
  {
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitForAsync(() => viewModel.CanUseAdmin);
    Click(window, Find<Button>(window, "RailSettings"));
    await WaitForAsync(() => Find<ItemsControl>(window, "AccessTagRows").ItemCount > 0);
  }

  private static Button AccessTagRowButton(Window window, string name)
  {
    Dispatcher.UIThread.RunJobs();
    return Find<ItemsControl>(window, "AccessTagRows").GetVisualDescendants().OfType<Button>()
      .Single(b => b.Name == "AccessTagRow" && b.DataContext is AccessTagRow row && row.Name == name);
  }

  // The single visible control with this name inside a template (Find stops at the first name scope).
  private static T Named<T>(Window window, string name)
    where T : Control
  {
    Dispatcher.UIThread.RunJobs();
    return window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name && c.IsEffectivelyVisible);
  }

  // An Access administrator (or whatever the permissions say) with Coding review (used, updating) and Billing hold.
  private static Mock<IScriniumApiClient> AccessTagAdminApi(params string[] permissions)
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(permissions);
    apiClient.Setup(c => c.GetAdminAccessTagsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([CodingTag, BillingTag]);
    apiClient.Setup(c => c.GetRoutingMapAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new RoutingMap(
      [CodingGroup, BillingGroup],
      [new TagSummary(CodingTag.Id, CodingTag.Name, CodingTag.Color, null, false), new TagSummary(BillingTag.Id, BillingTag.Name, BillingTag.Color, null, false)],
      [
        new RoutingMapCell(CodingGroup.Id, CodingTag.Id, false, true, "write", true),
        new RoutingMapCell(BillingGroup.Id, CodingTag.Id, true, false, null, false),
        new RoutingMapCell(BillingGroup.Id, BillingTag.Id, false, false, "read", false),
      ]));
    apiClient.Setup(c => c.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([], null));
    apiClient.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([], null));
    return apiClient;
  }
}