using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Account;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The account menu and the "My account" window (UI-33): who is signed in, their groups, their roles with the groups
/// that give them, and what they may do. It shows the access in effect, never a role the API doesn't honour yet.
/// </summary>
public sealed partial class AccountViewModel : ObservableObject
{
  /// <summary>Shown when the token couldn't be renewed.</summary>
  public const string RefreshFailedMessage = "Your access couldn't be refreshed. Try again shortly.";

  /// <summary>Shown in place of the groups.</summary>
  public const string NoGroupsText = "You aren't in any groups.";

  /// <summary>Shown in place of the roles.</summary>
  public const string NoRolesText = "You have no extra roles.";

  /// <summary>Under the groups.</summary>
  public const string GroupsNote = "Groups come from your organization's sign-in system and can't be changed here.";

  /// <summary>Under Refresh my access: the API may read the groups up to a minute late.</summary>
  public const string RefreshNote = "Group changes can take a minute to show after a refresh.";

  private readonly IScriniumApiClient _apiClient;
  private readonly IAuthenticationService _authentication;
  private readonly TimeProvider _timeProvider;

  // Counts loads and sign-outs: an answer counts only while its number is the latest.
  private int _version;

  public AccountViewModel(IScriniumApiClient apiClient, IAuthenticationService authentication, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(authentication);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _apiClient = apiClient;
    _authentication = authentication;
    _timeProvider = timeProvider;
  }

  /// <summary>Raised when <c>GET /api/me</c> answered, so the main window follows the same profile.</summary>
  public event EventHandler<UserProfile>? ProfileLoaded;

  /// <summary>Raised when the person was signed out or the session ended: the window closes.</summary>
  public event EventHandler? Cleared;

  /// <summary>The last known profile, or <c>null</c> while unknown or signed out.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(
    nameof(HasProfile), nameof(Name), nameof(Initials), nameof(Email), nameof(HasEmail), nameof(ProviderText), nameof(HasProvider),
    nameof(Groups), nameof(HasNoGroups), nameof(Roles), nameof(HasNoRoles), nameof(Abilities), nameof(CheckedText), nameof(DetailsText))]
  public partial UserProfile? Profile { get; private set; }

  /// <summary><c>true</c> when the profile is known.</summary>
  public bool HasProfile => Profile is not null;

  /// <summary>The person's name; the sign-in's user name until the profile is known.</summary>
  public string Name => string.IsNullOrWhiteSpace(Profile?.DisplayName) ? MainWindowViewModel.DescribeSignedIn(_authentication.CurrentUser) : Profile.DisplayName;

  /// <summary>The avatar's letters.</summary>
  public string Initials => MainWindowViewModel.Initials(Name);

  /// <summary>The person's email, or <c>null</c>.</summary>
  public string? Email => Profile?.Email;

  /// <summary><c>true</c> when the email is known.</summary>
  public bool HasEmail => !string.IsNullOrWhiteSpace(Email);

  /// <summary>"Signed in through keycloak", or <c>null</c> when the provider is unknown.</summary>
  public string? ProviderText => HasProvider ? "Signed in through " + Profile?.Provider : null;

  /// <summary><c>true</c> when the identity provider is known.</summary>
  public bool HasProvider => !string.IsNullOrWhiteSpace(Profile?.Provider);

  /// <summary>The names of the person's groups.</summary>
  public IReadOnlyList<string> Groups => Profile?.Groups.Select(g => g.Name).ToList() ?? [];

  /// <summary><c>true</c> when the person is known to be in no group.</summary>
  public bool HasNoGroups => Profile is { Groups.Count: 0 };

  /// <summary>The person's roles without the User role, which everyone has.</summary>
  public IReadOnlyList<AccountRoleItem> Roles =>
    Profile is null ? [] : AccountText.ListedRoles(Profile).Select(r => new AccountRoleItem(r.Name, AccountText.Through(r.Through))).ToList();

  /// <summary><c>true</c> when the person is known to have only the User role.</summary>
  public bool HasNoRoles => Profile is not null && Roles.Count == 0;

  /// <summary>What the person can do, in plain words.</summary>
  public IReadOnlyList<string> Abilities => Profile is null ? [] : [PermissionText.Everyone, .. Profile.Permissions.Select(PermissionText.For)];

  /// <summary>"Access last checked today at 14:32", or <c>null</c> while unknown.</summary>
  public string? CheckedText => Profile is null ? null : AccountText.Checked(Profile.AccessCheckedAt, _timeProvider.GetUtcNow(), _timeProvider.LocalTimeZone);

  /// <summary>The text Copy details puts on the clipboard; empty while the profile is unknown.</summary>
  public string DetailsText => Profile is null ? string.Empty : AccountText.Details(Profile);

  /// <summary>Why the last load or refresh failed, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasError))]
  public partial string? Error { get; private set; }

  /// <summary><c>true</c> while <see cref="Error"/> shows.</summary>
  public bool HasError => Error is not null;

  /// <summary><c>true</c> after Copy details, until the window closes or reloads.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(CopyText))]
  public partial bool IsCopied { get; private set; }

  /// <summary>The copy button's text.</summary>
  public string CopyText => IsCopied ? "Copied" : "Copy details";

  /// <summary>Shows a profile the main window loaded; <c>null</c> when it has none.</summary>
  public void SetProfile(UserProfile? profile) => Profile = profile;

  /// <summary>Somebody signed in: the menu shows their user name until the profile arrives.</summary>
  public void OnSignedIn()
  {
    OnPropertyChanged(nameof(Name));
    OnPropertyChanged(nameof(Initials));
  }

  /// <summary>Remembers that the details were copied.</summary>
  public void MarkCopied() => IsCopied = true;

  /// <summary>The window closed: the copy button starts over.</summary>
  public void OnWindowClosed() => IsCopied = false;

  /// <summary>Forgets the person (sign-out, or the session ended); answers still on their way are dropped.</summary>
  public void Clear()
  {
    _version++;
    Profile = null;
    Error = null;
    IsCopied = false;
    Cleared?.Invoke(this, EventArgs.Empty);
  }

  /// <summary>Asks the API who the person is. A failure keeps the last known profile and sets <see cref="Error"/>.</summary>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private async Task LoadAsync()
  {
    if (!_authentication.IsSignedIn)
    {
      return;
    }

    int version = ++_version;
    Error = null;
    IsCopied = false;
    try
    {
      UserProfile profile = await _apiClient.GetMeAsync();
      if (version == _version)
      {
        Profile = profile;
        ProfileLoaded?.Invoke(this, profile);
      }
    }
    catch (ScriniumApiException ex)
    {
      if (version == _version)
      {
        Error = ex.Message;
      }
    }
  }

  /// <summary>Refresh my access: a new token makes the API read the groups and roles again. Disabled while it runs.</summary>
  [RelayCommand]
  private async Task RefreshAccessAsync()
  {
    // Also drops an answer for the old token that is still on its way.
    int version = ++_version;
    Error = null;
    bool renewed = await _authentication.RenewAsync();
    if (version != _version || !_authentication.IsSignedIn)
    {
      // Signed out meanwhile, or the window was opened again and loads by itself.
      return;
    }

    if (!renewed)
    {
      Error = RefreshFailedMessage;
      return;
    }

    await LoadAsync();
  }
}