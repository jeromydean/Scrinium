using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Account;

namespace Scrinium.Desktop.Tests;

// UI-33: the account button's menu and the "My account" window.
public sealed partial class MainWindowTests
{
  private static readonly DateTimeOffset AccessCheckedAt = new(2026, 12, 24, 14, 32, 5, TimeSpan.Zero);

  [AvaloniaFact]
  public async Task AccountButton_SignedIn_NamesThePersonAndOpensTheMenu()
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(AccountApi(Jane()).Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Button account = Find<Button>(window, "AccountButton");

      Click(window, account);

      Assert.Equal("Account: user", AutomationProperties.GetName(account));
      Assert.Equal("Your account", ToolTip.GetTip(account));
      MenuFlyout menu = Assert.IsType<MenuFlyout>(account.Flyout);
      Assert.True(menu.IsOpen);
      Assert.Equal(
        ["AccountHeaderItem", "AccountDetailsItem", "AccountPreferencesItem", "AccountSignOutItem"],
        menu.Items.OfType<MenuItem>().Select(i => i.Name).ToList());
      Assert.Equal(["My account", "Preferences", "Sign out"], menu.Items.OfType<MenuItem>().Skip(1).Select(i => i.Header as string).ToList());
      MenuItem header = AccountMenuItem(window, "AccountHeaderItem");
      Assert.False(header.IsEffectivelyEnabled);
      Assert.Equal(["Jane Doe", "jane@example.com"], Assert.IsType<StackPanel>(header.Header).Children.OfType<TextBlock>().Select(t => t.Text));
      string path = ViewCapture.SavePng(TopLevel.GetTopLevel(header) ?? throw new InvalidOperationException("The menu isn't shown."), "account-menu");
      Assert.True(File.Exists(path));
      menu.Hide();
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task AccountMenuPreferences_Clicked_ShowsPreferences()
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(AccountApi(Jane()).Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      ClickAccountItem(window, "AccountPreferencesItem");

      Assert.True(viewModel.IsPreferencesShown);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task AccountWindow_Contributor_ShowsGroupsRolesAndAbilitiesInLightAndDarkAndEscClosesIt()
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(AccountApi(Jane()).Object, SignedInFlow(), accountClock: new FakeTimeProvider(AccessCheckedAt));
    try
    {
      AccountWindow dialog = await OpenAccountAsync(window, viewModel);

      Assert.Equal("Jane Doe", Named<TextBlock>(dialog, "AccountName").Text);
      Assert.Equal("jane@example.com", Named<TextBlock>(dialog, "AccountEmail").Text);
      Assert.Equal("Signed in through keycloak", Named<TextBlock>(dialog, "AccountProvider").Text);
      Assert.Equal(["engineering", "scrinium-users"], RowTexts(dialog, "AccountGroups"));
      Assert.Equal(["Contributor", "through scrinium-users"], RowTexts(dialog, "AccountRoles"));
      Assert.Equal(["Search and open documents shared with you", "Upload documents"], RowTexts(dialog, "AccountAbilities"));
      Assert.Equal("Access last checked today at 14:32", Named<TextBlock>(dialog, "AccountCheckedText").Text);
      Assert.False(Find<TextBlock>(dialog, "AccountNoGroups").IsVisible);
      Assert.False(Find<TextBlock>(dialog, "AccountNoRoles").IsVisible);
      Assert.False(Find<TextBlock>(dialog, "AccountError").IsVisible);
      dialog.RequestedThemeVariant = ThemeVariant.Light;
      Assert.True(File.Exists(ViewCapture.SavePng(dialog, "account-window-light")));
      dialog.RequestedThemeVariant = ThemeVariant.Dark;
      Assert.True(File.Exists(ViewCapture.SavePng(dialog, "account-window-dark")));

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
  public async Task AccountWindow_NoGroupsAndNoRoles_ShowsTheEmptyStatesAndCloseClosesIt()
  {
    UserProfile loner = new(Guid.NewGuid(), "loner", [], null, null, [], [new UserRole(UserRole.EveryoneKey, "User", [])], AccessCheckedAt);
    (MainWindow window, MainWindowViewModel viewModel) = Show(AccountApi(loner).Object, SignedInFlow());
    try
    {
      AccountWindow dialog = await OpenAccountAsync(window, viewModel);

      Assert.Equal("You aren't in any groups.", Named<TextBlock>(dialog, "AccountNoGroups").Text);
      Assert.True(Named<TextBlock>(dialog, "AccountNoGroups").IsEffectivelyVisible);
      Assert.Equal("You have no extra roles.", Named<TextBlock>(dialog, "AccountNoRoles").Text);
      Assert.True(Named<TextBlock>(dialog, "AccountNoRoles").IsEffectivelyVisible);
      Assert.Equal(["Search and open documents shared with you"], RowTexts(dialog, "AccountAbilities"));
      Assert.False(Find<TextBlock>(dialog, "AccountEmail").IsVisible);
      Assert.True(File.Exists(ViewCapture.SavePng(dialog, "account-window-empty")));

      Click(dialog, Named<Button>(dialog, "CloseAccountButton"));

      Assert.Empty(window.OwnedWindows);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task AccountWindow_ManyGroups_ScrollsAndKeepsTheButtonsInView()
  {
    UserProfile busy = Jane() with { Groups = Enumerable.Range(1, 60).Select(i => new UserGroup(Guid.NewGuid(), $"group-{i}")).ToList() };
    (MainWindow window, MainWindowViewModel viewModel) = Show(AccountApi(busy).Object, SignedInFlow());
    try
    {
      AccountWindow dialog = await OpenAccountAsync(window, viewModel);

      ScrollViewer scroll = Named<ItemsControl>(dialog, "AccountGroups").FindAncestorOfType<ScrollViewer>() ?? throw new InvalidOperationException("The content doesn't scroll.");
      Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
      Assert.True(dialog.Bounds.Height <= dialog.MaxHeight);
      Click(dialog, Named<Button>(dialog, "CloseAccountButton"));
      Assert.Empty(window.OwnedWindows);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task AccountWindow_CopyDetails_PutsThemOnTheClipboardAndSaysCopied()
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(AccountApi(Jane()).Object, SignedInFlow());
    try
    {
      AccountWindow dialog = await OpenAccountAsync(window, viewModel);
      IClipboard clipboard = dialog.Clipboard ?? throw new InvalidOperationException("The headless window has no clipboard.");

      Click(dialog, Named<Button>(dialog, "CopyAccountButton"));
      await WaitForAsync(() => viewModel.Account.IsCopied);

      Assert.Equal(viewModel.Account.DetailsText, await clipboard.TryGetTextAsync());
      Assert.Equal("Copied", Named<Button>(dialog, "CopyAccountButton").Content);
      dialog.Close();
      Assert.False(viewModel.Account.IsCopied);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task AccountWindow_RefreshFails_ShowsTheError()
  {
    // The session has no refresh token, so it can't be renewed.
    (MainWindow window, MainWindowViewModel viewModel) = Show(AccountApi(Jane()).Object, SignedInFlow());
    try
    {
      AccountWindow dialog = await OpenAccountAsync(window, viewModel);

      Click(dialog, Named<Button>(dialog, "RefreshAccessButton"));
      await WaitForAsync(() => viewModel.Account.HasError);

      TextBlock error = Named<TextBlock>(dialog, "AccountError");
      Assert.True(error.IsVisible);
      Assert.Equal("Your access couldn't be refreshed. Try again shortly.", error.Text);
      dialog.Close();
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task AccountWindow_SessionEndsDuringARefresh_Closes()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, IdToken("user"), "refresh-1"));
    Mock<ITokenClient> tokens = new();
    tokens.Setup(t => t.RefreshAsync("refresh-1", It.IsAny<CancellationToken>())).ReturnsAsync(TokenRefreshResult.SessionEnded("invalid_grant"));
    (MainWindow window, MainWindowViewModel viewModel) = Show(AccountApi(Jane()).Object, flow.Object, tokenClient: tokens.Object);
    try
    {
      AccountWindow dialog = await OpenAccountAsync(window, viewModel);

      Click(dialog, Named<Button>(dialog, "RefreshAccessButton"));
      await WaitForAsync(() => window.OwnedWindows.Count == 0);

      Assert.False(viewModel.IsSignedIn);
      Assert.False(Find<Button>(window, "AccountButton").IsVisible);
      Assert.Equal(MainWindowViewModel.SessionEndedMessage, viewModel.SignInError);
    }
    finally
    {
      window.Close();
    }
  }

  private static UserProfile Jane() => new(
    Guid.NewGuid(),
    "Jane Doe",
    ["documents.upload"],
    "jane@example.com",
    "keycloak",
    [new UserGroup(Guid.NewGuid(), "engineering"), new UserGroup(Guid.NewGuid(), "scrinium-users")],
    [new UserRole(UserRole.EveryoneKey, "User", []), new UserRole("contributor", "Contributor", ["scrinium-users"])],
    AccessCheckedAt);

  private static Mock<IScriniumApiClient> AccountApi(UserProfile profile)
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    apiClient.Setup(c => c.GetMeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(profile);
    return apiClient;
  }

  private static async Task<AccountWindow> OpenAccountAsync(MainWindow window, MainWindowViewModel viewModel)
  {
    await viewModel.SignInCommand.ExecuteAsync(null);
    ClickAccountItem(window, "AccountDetailsItem");
    AccountWindow dialog = Assert.IsType<AccountWindow>(Assert.Single(window.OwnedWindows));
    await WaitForAsync(() => viewModel.Account.HasProfile);
    return dialog;
  }

  private static List<string?> RowTexts(Window dialog, string list) =>
    Named<ItemsControl>(dialog, list).GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();

  private static MenuItem AccountMenuItem(Window window, string name) =>
    Assert.IsType<MenuFlyout>(Find<Button>(window, "AccountButton").Flyout).Items.OfType<MenuItem>().Single(i => i.Name == name);

  // Opens the menu with a real click; the item then raises its own Click, as in ClickMenuItem (the popup is out of the mouse's reach).
  private static void ClickAccountItem(Window window, string name)
  {
    Click(window, Find<Button>(window, "AccountButton"));
    MenuItem item = AccountMenuItem(window, name);
    Find<Button>(window, "AccountButton").Flyout?.Hide();
    Dispatcher.UIThread.RunJobs();
    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    Dispatcher.UIThread.RunJobs();
  }
}