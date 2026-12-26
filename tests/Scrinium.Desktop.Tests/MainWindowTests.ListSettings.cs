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

// POC-5 slice 6: Settings → Tags and Document types for a Records manager (metadata.manage), and the Admin rail for
// callers with either system.health or metadata.manage.
public sealed partial class MainWindowTests
{
  private static readonly DateTimeOffset ListCreated = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
  private static readonly AdminListEntry FinanceEntry = new(Guid.NewGuid(), "Finance", "teal", "Money in and out", false, 12, ListCreated, "admin");
  private static readonly AdminListEntry DraftsEntry = new(Guid.NewGuid(), "Drafts", "amber", null, false, 0, ListCreated, "jane");
  private static readonly AdminListEntry OldEntry = new(Guid.NewGuid(), "Old", "red", null, true, 3, ListCreated, "admin");
  private static readonly AdminListEntry ContractEntry = new(Guid.NewGuid(), "Contract", null, "Signed agreements", false, 4, ListCreated, "admin");

  [AvaloniaFact]
  public async Task RailAdmin_MetadataManageOnly_OpensTagsWithTheSystemPagesDisabled()
  {
    Mock<IScriniumApiClient> apiClient = ListAdminApi(UserProfile.MetadataManage);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.CanUseAdmin);
      Assert.True(Find<Button>(window, "RailSettings").IsEffectivelyVisible);
      Assert.False(Find<Control>(window, "HealthBadgeButton").IsVisible);

      Click(window, Find<Button>(window, "RailSettings"));
      await WaitForAsync(() => Find<ItemsControl>(window, "TagRows").ItemCount == 2);

      Assert.True(Find<Control>(window, "TagsPage").IsVisible);
      Assert.False(Find<Control>(window, "SystemStatusPage").IsVisible);
      Assert.Contains("selected", Find<Button>(window, "NavTags").Classes);
      Button systemStatus = Find<Button>(window, "NavSystemStatus");
      Assert.False(systemStatus.IsEffectivelyEnabled);
      Assert.Equal(SettingsViewModel.NeedsSystemHealth, ToolTip.GetTip(systemStatus));
      Assert.False(Find<Button>(window, "NavSearchIndex").IsEffectivelyEnabled);
      apiClient.Verify(c => c.GetHealthAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SettingsNav_SystemHealthOnly_TagsAndDocumentTypesDisabledWithTheRoleTheyNeed()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    AnswerHealth(apiClient, HealthReportOf([]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await OpenSettingsAsync(window, viewModel);

      foreach (string name in new[] { "NavTags", "NavDocumentTypes" })
      {
        Button entry = Find<Button>(window, name);
        Assert.False(entry.IsEffectivelyEnabled);
        Assert.Equal(SettingsViewModel.NeedsMetadataManage, ToolTip.GetTip(entry));
        Assert.True(ToolTip.GetShowOnDisabled(entry));
      }

      apiClient.Verify(c => c.GetAdminListAsync(It.IsAny<MetadataListKind>(), It.IsAny<CancellationToken>()), Times.Never);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TagsPage_NewTagTypedAndSaved_CreatesItWithTheChosenColour()
  {
    Mock<IScriniumApiClient> apiClient = ListAdminApi(UserProfile.MetadataManage);
    AdminListEntry legal = new(Guid.NewGuid(), "Legal", "purple", null, false, 0, ListCreated, "admin");
    apiClient.Setup(c => c.CreateAdminListEntryAsync(MetadataListKind.Tags, It.IsAny<ListEntryChange>(), It.IsAny<CancellationToken>()))
      .Callback(() => apiClient.Setup(c => c.GetAdminListAsync(MetadataListKind.Tags, It.IsAny<CancellationToken>())).ReturnsAsync([FinanceEntry, DraftsEntry, OldEntry, legal]))
      .ReturnsAsync(legal);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenTagsAsync(window, viewModel);

      Click(window, Find<Button>(window, "NewTagButton"));
      Assert.True(Find<Control>(window, "TagEditor").IsVisible);
      Assert.Equal("New tag", Find<TextBlock>(window, "TagEditorTitle").Text);
      TypeInto(window, Find<TextBox>(window, "TagNameBox"), "Legal");
      Button purple = Find<ItemsControl>(window, "TagSwatches").GetVisualDescendants().OfType<Button>().Single(b => b.Name == "TagSwatch" && ToolTip.GetTip(b) as string == "purple");
      Click(window, purple);
      Click(window, Find<Button>(window, "TagSaveButton"));
      await WaitForAsync(() => !Find<Control>(window, "TagEditor").IsVisible);

      apiClient.Verify(c => c.CreateAdminListEntryAsync(MetadataListKind.Tags, new ListEntryChange("Legal", "purple", ""), It.IsAny<CancellationToken>()), Times.Once);
      await WaitForAsync(() => Find<ItemsControl>(window, "TagRows").ItemCount == 3);
      Assert.Contains("Legal", TextsIn(Find<ItemsControl>(window, "TagRows")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TagsPage_UsedTagClicked_DeleteDisabledWithTheReasonAndArchiveWorks()
  {
    Mock<IScriniumApiClient> apiClient = ListAdminApi(UserProfile.MetadataManage);
    apiClient.Setup(c => c.ArchiveAdminListEntryAsync(MetadataListKind.Tags, FinanceEntry.Id, It.IsAny<CancellationToken>())).ReturnsAsync(FinanceEntry with { Archived = true });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenTagsAsync(window, viewModel);

      Click(window, TagRow(window, "Finance"));
      Assert.Equal("Finance", Find<TextBox>(window, "TagNameBox").Text);
      Button delete = Find<Button>(window, "TagDeleteButton");
      Assert.False(delete.IsEffectivelyEnabled);
      Assert.Equal("Used by 12 documents; archive it instead", ToolTip.GetTip(delete));
      Assert.True(ToolTip.GetShowOnDisabled(delete));

      Click(window, Find<Button>(window, "TagArchiveButton"));
      await WaitForAsync(() => Find<Button>(window, "TagRestoreButton").IsVisible);

      apiClient.Verify(c => c.ArchiveAdminListEntryAsync(MetadataListKind.Tags, FinanceEntry.Id, It.IsAny<CancellationToken>()), Times.Once);
      Assert.False(Find<Button>(window, "TagArchiveButton").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TagsPage_ShowArchivedTicked_ListsTheArchivedTag()
  {
    Mock<IScriniumApiClient> apiClient = ListAdminApi(UserProfile.MetadataManage);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenTagsAsync(window, viewModel);
      Assert.DoesNotContain("Old", TextsIn(Find<ItemsControl>(window, "TagRows")));

      Click(window, Find<CheckBox>(window, "TagShowArchived"));
      Dispatcher.UIThread.RunJobs();

      Assert.Equal(3, Find<ItemsControl>(window, "TagRows").ItemCount);
      Assert.Contains("archived", TextsIn(TagRow(window, "Old")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DocumentTypesPage_DuplicateNameSaved_ShowsTheServersReason()
  {
    Mock<IScriniumApiClient> apiClient = ListAdminApi(UserProfile.MetadataManage);
    apiClient.Setup(c => c.CreateAdminListEntryAsync(MetadataListKind.DocumentTypes, It.IsAny<ListEntryChange>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("Another entry already has this name (archived ones count too).", System.Net.HttpStatusCode.Conflict));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenTagsAsync(window, viewModel);
      Click(window, Find<Button>(window, "NavDocumentTypes"));
      await WaitForAsync(() => Find<ItemsControl>(window, "TypeRows").ItemCount == 1);

      Click(window, Find<Button>(window, "NewDocumentTypeButton"));
      TypeInto(window, Find<TextBox>(window, "TypeNameBox"), "contract");
      Click(window, Find<Button>(window, "TypeSaveButton"));
      await WaitForAsync(() => Find<TextBlock>(window, "TypeEditorError").IsVisible);

      Assert.Equal("Another entry already has this name (archived ones count too).", Find<TextBlock>(window, "TypeEditorError").Text);
      Assert.True(Find<Control>(window, "TypeEditor").IsVisible);
      apiClient.Verify(c => c.CreateAdminListEntryAsync(MetadataListKind.DocumentTypes, It.Is<ListEntryChange>(e => e.Name == "contract" && e.Color == null && e.Description == "" && e.StatusIds!.Count == 0), It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TagsAndDocumentTypesPages_Shown_SaveLightAndDarkScreenshots()
  {
    Mock<IScriniumApiClient> apiClient = ListAdminApi(UserProfile.MetadataManage);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    window.Width = 1440;
    window.Height = 900;
    try
    {
      await OpenTagsAsync(window, viewModel);
      Click(window, TagRow(window, "Finance"));
      Dispatcher.UIThread.RunJobs();

      string tagsLight = ViewCapture.SavePng(window, "settings-tags-light");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      string tagsDark = ViewCapture.SavePng(window, "settings-tags-dark");

      Click(window, Find<Button>(window, "NavDocumentTypes"));
      await WaitForAsync(() => Find<ItemsControl>(window, "TypeRows").ItemCount == 1);
      Click(window, Find<Button>(window, "NewDocumentTypeButton"));
      Dispatcher.UIThread.RunJobs();
      string typesDark = ViewCapture.SavePng(window, "settings-document-types-dark");
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
      Dispatcher.UIThread.RunJobs();
      string typesLight = ViewCapture.SavePng(window, "settings-document-types-light");

      Assert.All([tagsLight, tagsDark, typesDark, typesLight], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  private static async Task OpenTagsAsync(MainWindow window, MainWindowViewModel viewModel)
  {
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitForAsync(() => viewModel.CanUseAdmin);
    Click(window, Find<Button>(window, "RailSettings"));
    await WaitForAsync(() => Find<ItemsControl>(window, "TagRows").ItemCount > 0);
  }

  private static Button TagRow(Window window, string name)
  {
    Dispatcher.UIThread.RunJobs();
    return Find<ItemsControl>(window, "TagRows").GetVisualDescendants().OfType<Button>()
      .Single(b => b.Name == "TagRow" && b.DataContext is MetadataListRow row && row.Name == name);
  }

  // A Records manager (or whatever the permissions say) with tags Finance, Drafts and the archived Old, and one type.
  private static Mock<IScriniumApiClient> ListAdminApi(params string[] permissions)
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(permissions);
    apiClient.Setup(c => c.GetAdminListAsync(MetadataListKind.Tags, It.IsAny<CancellationToken>())).ReturnsAsync([FinanceEntry, DraftsEntry, OldEntry]);
    apiClient.Setup(c => c.GetAdminListAsync(MetadataListKind.DocumentTypes, It.IsAny<CancellationToken>())).ReturnsAsync([ContractEntry]);
    apiClient.Setup(c => c.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([], null));
    apiClient.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([], null));
    return apiClient;
  }
}