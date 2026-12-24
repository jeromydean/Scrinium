using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Scrinium.Client.Account;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Account;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-33: the account button's menu opens "My account", which shows the dev user's groups and Contributor through
/// scrinium-users; Refresh my access gets a new token from Keycloak and moves the last-checked time; Esc closes it.
/// A second window shows the dev admin's roles with the groups that give them.
/// </summary>
public sealed class AccountCheck : ILiveCheck
{
  public string Name => "account";

  public string Description => "the account menu and My account: groups, roles and why, Refresh my access with a new token; the admin's roles in a second window";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveTokens tokens = session.Tokens ?? throw new LiveCheckFailedException("The session has no token information.");
    LiveSession.Expect(tokens.HasRefreshToken, "A refresh token was given (run docker/ui-live-check.ps1, which sets SCRINIUM_LIVE_REFRESH_TOKEN).");
    LiveWitness witness = session.Witness
      ?? throw new LiveCheckFailedException($"No second user: run docker/ui-live-check.ps1, which sets {LiveCheckOptions.WitnessTokenVariable}.");

    AccountViewModel account = session.ViewModel.Account;
    AccountWindow window = await OpenAsync(session, "account-menu", ct);
    Describe(session, account);
    LiveSession.Expect(account.Email == "user@example.com" && account.HasProvider, "The window shows the user's email and identity provider.");
    LiveSession.Expect(account.Groups.SequenceEqual(["engineering", "scrinium-users"]), "The user's groups are engineering and scrinium-users.");
    LiveSession.Expect(account.Roles.SequenceEqual([new AccountRoleItem("Contributor", "through scrinium-users")]), "The user is Contributor through scrinium-users.");
    session.SaveScreenshotOf(window, "account-window");

    string? tokenBefore = tokens.Store.Current?.AccessToken;
    DateTimeOffset checkedBefore = CheckedAt(account);
    LiveSession.ClickInPopup(NamedControlFinder.Find<Button>(window, "RefreshAccessButton"));
    await session.WaitForAsync(() => account.HasError || CheckedAt(account) > checkedBefore, "a later last-checked time", ct);
    LiveSession.Expect(!account.HasError, "Refresh my access worked: " + account.Error);
    LiveSession.Expect(tokens.Store.Current?.AccessToken is { } renewed && renewed != tokenBefore, "Refresh my access stored a different access token.");
    session.Note($"Access checked {checkedBefore:HH:mm:ss.fff}, after the refresh {CheckedAt(account):HH:mm:ss.fff} (UTC).");
    session.SaveScreenshotOf(window, "account-window-refreshed");
    await CloseAsync(session, window, ct);

    await AdminAsync(session, witness, ct);
  }

  private static async Task AdminAsync(LiveSession session, LiveWitness witness, CancellationToken ct)
  {
    MainWindowViewModel viewModel = witness.ViewModel;
    MainWindow adminWindow = new() { DataContext = viewModel, Width = 1440, Height = 900 };
    // WebView2 can't run headless (as in the main window).
    adminWindow.PageWebViewFactory = () => null;
    adminWindow.Show();
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();
      LiveSession.Expect(viewModel.IsSignedIn, "The admin window signed in: " + viewModel.SignInError);
      LiveSession admin = session.For(adminWindow, viewModel, witness.ApiClient, session.Upload);
      AccountWindow window = await OpenAsync(admin, null, ct);
      AccountViewModel account = viewModel.Account;
      Describe(admin, account);
      LiveSession.Expect(
        account.Roles.Select(r => r.Name).SequenceEqual(["Contributor", "System administrator", "Access administrator", "Records manager"]),
        "The admin has the four administrator roles.");
      LiveSession.Expect(account.Roles.All(r => r.ThroughText.Contains("scrinium-admins", StringComparison.Ordinal)), "Each comes through scrinium-admins.");
      LiveSession.Expect(account.Roles[0].ThroughText == "through scrinium-admins, scrinium-users", "Contributor comes through both groups.");
      admin.SaveScreenshotOf(window, "account-window-admin");
      await CloseAsync(admin, window, ct);
    }
    finally
    {
      adminWindow.Close();
    }
  }

  private static async Task<AccountWindow> OpenAsync(LiveSession session, string? menuScreenshot, CancellationToken ct)
  {
    await session.WaitForAsync(() => session.ViewModel.Profile is not null, "the profile", ct);
    Button button = session.Find<Button>("AccountButton");
    session.Click(button);
    MenuFlyout menu = button.Flyout as MenuFlyout ?? throw new LiveCheckFailedException("The account button has no menu.");
    await session.WaitForAsync(() => menu.IsOpen, "the account menu to open", ct);
    if (menuScreenshot is not null)
    {
      session.SaveScreenshot(menuScreenshot);
    }

    // The menu is a popup; its item raises Click as a click on it would, after the menu closes.
    MenuItem item = menu.Items.OfType<MenuItem>().SingleOrDefault(i => i.Name == "AccountDetailsItem") ?? throw new LiveCheckFailedException("The menu has no My account.");
    DateTimeOffset opened = session.UtcNow;
    menu.Hide();
    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    await session.WaitForAsync(() => session.Window.OwnedWindows.Count == 1 && session.ViewModel.Account.HasProfile, "My account to open", ct);
    AccountWindow window = session.Window.OwnedWindows[0] as AccountWindow ?? throw new LiveCheckFailedException("My account opens its window.");

    // The window asks the API again when it opens.
    await session.WaitForAsync(() => !session.ViewModel.Account.LoadCommand.IsRunning, "My account to load", ct);
    LiveSession.Expect(!session.ViewModel.Account.HasError, "My account loaded without an error: " + session.ViewModel.Account.Error);
    session.Note($"Opened and loaded in {(session.UtcNow - opened).TotalMilliseconds:0} ms.");
    return window;
  }

  private static void Describe(LiveSession session, AccountViewModel account)
  {
    session.Note($"{account.Name} <{account.Email}>, {account.ProviderText}; groups: {string.Join(", ", account.Groups)}");
    session.Note("Roles: " + string.Join("; ", account.Roles.Select(r => $"{r.Name} {r.ThroughText}")));
    session.Note("Can: " + string.Join("; ", account.Abilities));
  }

  private static DateTimeOffset CheckedAt(AccountViewModel account) =>
    account.Profile?.AccessCheckedAt ?? throw new LiveCheckFailedException("My account has no profile.");

  private static async Task CloseAsync(LiveSession session, Window window, CancellationToken ct)
  {
    LiveSession.PressKeyIn(window, Key.Escape, PhysicalKey.Escape);
    await session.WaitForAsync(() => session.Window.OwnedWindows.Count == 0, "Esc to close My account", ct);
  }
}