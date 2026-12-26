using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.Home;
using Scrinium.Client.Preferences;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The main window: shows the API's address, whether it can be reached and who is signed in, and
/// holds the search (<see cref="Search"/>), the uploads (<see cref="Upload"/>) and the open
/// documents (<see cref="Documents"/>, DOCK-1).
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
  /// <summary>Shown when the identity provider ended the session (it refused to renew it).</summary>
  public const string SessionEndedMessage = "Your session has ended. Sign in again.";

  private static readonly char[] InitialsSeparators = [' ', '.', '-', '_'];

  private readonly IScriniumApiClient _apiClient;
  private readonly IAuthenticationService _authentication;
  private readonly LocalPreferencesService _preferences;

  // The UI thread's context, captured at construction: SessionEnded can be raised on an HTTP thread.
  private readonly SynchronizationContext? _uiContext;

  // Bumped by every API check; an older answer is dropped.
  private int _apiCheck;

  public MainWindowViewModel(
    IScriniumApiClient apiClient,
    IAuthenticationService authentication,
    IOptions<ScriniumClientOptions> options,
    SearchViewModel search,
    UploadViewModel upload,
    DocumentWorkspaceViewModel documents,
    HomeViewModel home,
    SystemStatusViewModel systemStatus,
    ProcessingViewModel processing,
    SettingsViewModel settings,
    HelpViewModel help,
    LocalPreferencesService preferences,
    PreferencesViewModel preferencesScreen,
    AccountViewModel account)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(authentication);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(search);
    ArgumentNullException.ThrowIfNull(upload);
    ArgumentNullException.ThrowIfNull(documents);
    ArgumentNullException.ThrowIfNull(home);
    ArgumentNullException.ThrowIfNull(systemStatus);
    ArgumentNullException.ThrowIfNull(processing);
    ArgumentNullException.ThrowIfNull(settings);
    ArgumentNullException.ThrowIfNull(help);
    ArgumentNullException.ThrowIfNull(preferences);
    ArgumentNullException.ThrowIfNull(preferencesScreen);
    ArgumentNullException.ThrowIfNull(account);
    if (!ReferenceEquals(processing.Upload, upload))
    {
      throw new ArgumentException("The Processing screen must show the same uploads as the window.", nameof(processing));
    }

    _apiClient = apiClient;
    _authentication = authentication;
    Search = search;
    Upload = upload;
    Documents = documents;
    Home = home;
    SystemStatus = systemStatus;
    Processing = processing;
    Settings = settings;
    Help = help;
    _preferences = preferences;
    Preferences = preferencesScreen;
    Account = account;
    ApiBaseUrl = options.Value.ApiBaseUrl.ToString();
    ApiHost = options.Value.ApiBaseUrl.Authority;
    HidePlanned = options.Value.HidePlanned;
    _uiContext = SynchronizationContext.Current;
    _authentication.SessionEnded += OnSessionEnded;
    Search.PropertyChanged += OnSearchPropertyChanged;
    Upload.Finished += OnUploadFinished;
    Documents.PropertyChanged += OnDocumentsPropertyChanged;
    Documents.TagFilterRequested += OnDocumentTagFilterRequested;
    Documents.FilterRequested += OnDocumentFilterRequested;
    Documents.TagCreated += (_, _) => _ = Search.Lists.LoadAsync();
    Documents.PropertiesSaved += (_, saved) => Search.ShowSaved(saved);
    Documents.DocumentHandedOn += (_, title) => StatusNote = HandedOnNote(title);
    Search.Preview.DocumentHandedOn += (_, title) => StatusNote = HandedOnNote(title);
    Processing.OpenRequested += OnProcessingOpenRequested;
    Upload.Accepted += (_, _) => Home.OnUploadAccepted();
    Home.SearchRequested += (_, search) => PendingHomeSearch = OpenFilteredSearchAsync(search);
    Home.ProcessingRequested += OnSettingsProcessingRequested;
    Home.UploadedDocumentRequested += OnProcessingOpenRequested;
    Home.DocumentRequested += OnHomeDocumentRequested;
    Settings.ProcessingRequested += OnSettingsProcessingRequested;
    Documents.PagePressed += (_, _) => Search.DismissFilters();
    Search.Filters.Panel.PropertyChanged += OnFilterPanelChanged;
    Account.ProfileLoaded += (_, profile) => Profile = profile;
    RefreshSignedIn();
  }

  /// <summary>
  /// <c>true</c> while the search screen is too narrow for its preview, e.g. beside a
  /// document (UI-19; set by the view). The preview then stays closed, and while the main window has
  /// a beside pane, a selected result is shown there instead (<see cref="DocumentWorkspaceViewModel.PreviewAsync"/>).
  /// </summary>
  [ObservableProperty]
  public partial bool IsSearchNarrow { get; set; }

  partial void OnIsSearchNarrowChanged(bool value) => UpdatePreviewSuppressed();

  /// <summary>
  /// <c>true</c> while the preview would leave the results column too narrow (UI-27; set by the view): the
  /// preview then stays closed.
  /// </summary>
  [ObservableProperty]
  public partial bool IsPreviewCrowded { get; set; }

  partial void OnIsPreviewCrowdedChanged(bool value) => UpdatePreviewSuppressed();

  private void UpdatePreviewSuppressed() => Search.IsPreviewSuppressed = IsSearchNarrow || IsPreviewCrowded;

  private void OnSearchPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
  {
    // A search typed in the top bar while Processing, Settings or Preferences shows: its results come into view. The
    // search cleared by a sign-out brings nothing into view (Preferences stays).
    if (e.PropertyName == nameof(SearchViewModel.AnsweredQuery) && !IsDockShown && IsSignedIn)
    {
      ShowSearch();
    }

    if (e.PropertyName == nameof(SearchViewModel.SelectedResult)
      && IsSearchNarrow
      && IsSignedIn
      && Search.SelectedResult is { } item)
    {
      // The page loads in the background; the document shows its own errors.
      _ = Documents.PreviewAsync(item.BundleId, item.SheetId, Search.AnsweredQuery);
    }
  }

  /// <summary>The API's base address.</summary>
  public string ApiBaseUrl { get; }

  /// <summary>The API's host and port as the status bar shows them, e.g. <c>localhost:5000</c> (default ports left out).</summary>
  public string ApiHost { get; }

  /// <summary>
  /// <c>true</c> when the planned parts shown disabled (UI-28) are hidden (<see cref="ScriniumClientOptions.HidePlanned"/>).
  /// </summary>
  public bool HidePlanned { get; }

  /// <summary>The search box and result list.</summary>
  public SearchViewModel Search { get; }

  /// <summary>The upload list.</summary>
  public UploadViewModel Upload { get; }

  /// <summary>The status bar's index status and session timer (UI-29).</summary>
  public SystemStatusViewModel SystemStatus { get; }

  /// <summary>The open documents, shown as tabs beside the search tab (DOCK-1).</summary>
  public DocumentWorkspaceViewModel Documents { get; }

  /// <summary>Home (UI-23a, the rail's Home).</summary>
  public HomeViewModel Home { get; }

  /// <summary>The Processing screen (UI-20).</summary>
  public ProcessingViewModel Processing { get; }

  /// <summary>The Settings area (ADMIN-1, the rail's Admin).</summary>
  public SettingsViewModel Settings { get; }

  /// <summary>The top bar's Help menu (HELP-1).</summary>
  public HelpViewModel Help { get; }

  /// <summary>The Preferences screen (PREF-1, the rail's Preferences).</summary>
  public PreferencesViewModel Preferences { get; }

  /// <summary>The account menu and the "My account" window (UI-33).</summary>
  public AccountViewModel Account { get; }

  /// <summary>The person's preferences (PREF-1); the desktop app applies their theme.</summary>
  public LocalPreferencesService PreferencesService => _preferences;

  /// <summary>
  /// What is shown right of the rail: the dock, Home (UI-23a), the Processing screen (UI-20), Settings (ADMIN-1) or Preferences
  /// (PREF-1). The dock stays loaded while hidden.
  /// </summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsHomeShown), nameof(IsProcessingShown), nameof(IsDockShown), nameof(IsSettingsShown), nameof(IsPreferencesShown), nameof(IsRailSearchActive), nameof(IsRailOpenActive))]
  public partial AppArea ActiveArea { get; private set; }

  partial void OnActiveAreaChanged(AppArea value)
  {
    if (value != AppArea.Search)
    {
      CloseFlyouts();
    }

    UpdateAreaShown();
  }

  /// <summary>A click elsewhere that the window can't see, e.g. in the preview's page (UI-38): closes the flyouts.</summary>
  public void DismissFlyouts()
  {
    Search.DismissFilters();
    Documents.DismissFlyouts();
  }

  /// <summary>Closes the filter flyout and every document's flyout (Escape, or another screen is shown).</summary>
  /// <returns><c>true</c> when a flyout was closed.</returns>
  public bool CloseFlyouts() => Search.DismissFilters() | Documents.CloseFlyouts();

  /// <summary><c>true</c> while the Settings area is shown.</summary>
  public bool IsSettingsShown => ActiveArea == AppArea.Settings;

  /// <summary><c>true</c> while the Preferences screen is shown.</summary>
  public bool IsPreferencesShown => ActiveArea == AppArea.Preferences;

  /// <summary>Who is signed in and what they may do (<c>GET /api/me</c>), or <c>null</c> while unknown or signed out.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(CanUseAdmin), nameof(CanViewSystemHealth), nameof(CanManageMetadata), nameof(CanManageAccessTags), nameof(CanMaintainSystem))]
  public partial UserProfile? Profile { get; private set; }

  partial void OnProfileChanged(UserProfile? oldValue, UserProfile? newValue)
  {
    Account.SetProfile(newValue);
    Home.SetCaller(newValue?.PrincipalId, newValue?.DisplayName ?? _authentication.CurrentUser);
    Settings.CanMaintain = CanMaintainSystem;
    Settings.CanViewSystem = CanViewSystemHealth;
    Settings.CanManageMetadata = CanManageMetadata;
    Settings.CanManageAccessTags = CanManageAccessTags;
    if (oldValue?.Has(UserProfile.SystemHealth) != newValue?.Has(UserProfile.SystemHealth))
    {
      // Only on a change: turning it on again clears the counts until the next answer, and "My account" reloads the profile (UI-33).
      SystemStatus.SetHealthBadge(CanViewSystemHealth);
    }

    if (newValue is not null)
    {
      // Uploaded by's "Me" (POC-6, UI-11) shows before the first counts arrive.
      Search.Filters.SetCaller(newValue.PrincipalId, newValue.DisplayName);
    }

    if (!CanUseAdmin && IsSettingsShown)
    {
      ActiveArea = AppArea.Search;
    }

    UpdateAreaShown();
  }

  /// <summary>
  /// <c>true</c> when the rail shows Admin, which opens Settings: the caller has <c>system.health</c> (ADMIN-1) or
  /// <c>metadata.manage</c> (POC-5) or <c>access-tags.manage</c> (POC-5b). Everyone else has no Admin entry.
  /// </summary>
  public bool CanUseAdmin => CanViewSystemHealth || CanManageMetadata || CanManageAccessTags;

  /// <summary><c>true</c> when the caller may see System status, Search index and the problems badge (<c>system.health</c>).</summary>
  public bool CanViewSystemHealth => IsSignedIn && Profile?.Has(UserProfile.SystemHealth) == true;

  /// <summary><c>true</c> when the caller keeps the tag and document type lists (<c>metadata.manage</c>, POC-5).</summary>
  public bool CanManageMetadata => IsSignedIn && Profile?.Has(UserProfile.MetadataManage) == true;

  /// <summary><c>true</c> when the caller keeps the Access tags (<c>access-tags.manage</c>, POC-5b).</summary>
  public bool CanManageAccessTags => IsSignedIn && Profile?.Has(UserProfile.AccessTagsManage) == true;

  /// <summary><c>true</c> when the caller may rebuild, change settings and retry (<c>system.maintain</c>).</summary>
  public bool CanMaintainSystem => IsSignedIn && Profile?.Has(UserProfile.SystemMaintain) == true;

  private void UpdateAreaShown()
  {
    Home.IsShown = IsSignedIn && ActiveArea == AppArea.Home;
    Processing.IsShown = IsSignedIn && ActiveArea == AppArea.Processing;
    Settings.IsShown = CanUseAdmin && ActiveArea == AppArea.Settings;
  }

  /// <summary><c>true</c> while Home is shown.</summary>
  public bool IsHomeShown => ActiveArea == AppArea.Home;

  /// <summary><c>true</c> while the Processing screen is shown.</summary>
  public bool IsProcessingShown => ActiveArea == AppArea.Processing;

  /// <summary><c>true</c> while the dock (search and documents) is shown.</summary>
  public bool IsDockShown => ActiveArea == AppArea.Search;

  /// <summary><c>true</c> when the rail's Search is the active area: the dock shows the search tab.</summary>
  public bool IsRailSearchActive => IsDockShown && Documents.IsSearchActive;

  /// <summary><c>true</c> when the rail's Open is the active area: the dock shows a document.</summary>
  public bool IsRailOpenActive => IsDockShown && !Documents.IsSearchActive;

  /// <summary>The result of the last check, or <c>null</c> while none has finished.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(StatusText), nameof(IsApiReachable), nameof(HasApiProblem), nameof(ConnectionText))]
  public partial ApiStatus? Status { get; private set; }

  /// <summary><c>true</c> while a check is running.</summary>
  [ObservableProperty]
  public partial bool IsChecking { get; private set; }

  /// <summary>One sentence describing <see cref="Status"/>.</summary>
  public string StatusText => Describe(Status, ApiBaseUrl);

  /// <summary><c>true</c> when the last check reached the API (signed in or not).</summary>
  public bool IsApiReachable => Status is ApiStatus.Reachable or ApiStatus.SignInRequired;

  /// <summary><c>true</c> when the last check found the API unreachable or failing.</summary>
  public bool HasApiProblem => Status is ApiStatus.Error or ApiStatus.Unreachable;

  /// <summary>
  /// The status bar's connection text: "Connected to &lt;host&gt;" while the API is reachable, otherwise
  /// <see cref="StatusText"/> (checking, an error or unreachable).
  /// </summary>
  public string ConnectionText => IsApiReachable ? $"Connected to {ApiHost}" : StatusText;

  /// <summary><c>true</c> while a user is signed in.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsSignedOut))]
  [NotifyPropertyChangedFor(nameof(CanUseDocuments), nameof(CanUseAdmin), nameof(CanViewSystemHealth), nameof(CanManageMetadata), nameof(CanManageAccessTags), nameof(CanMaintainSystem))]
  public partial bool IsSignedIn { get; private set; }

  /// <summary><c>true</c> while nobody is signed in.</summary>
  public bool IsSignedOut => !IsSignedIn;

  /// <summary><c>true</c> when search and upload can be used (a user is signed in).</summary>
  public bool CanUseDocuments => IsSignedIn;

  /// <summary>
  /// A note in the status bar, e.g. after a hand-off (POC-5b): "You handed 'Invoice 10423' on; you can no longer
  /// see it". <c>null</c> for none; cleared at sign-out.
  /// </summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasStatusNote))]
  public partial string? StatusNote { get; private set; }

  /// <summary><c>true</c> while <see cref="StatusNote"/> shows.</summary>
  public bool HasStatusNote => StatusNote is not null;

  /// <summary>Returns the status bar's note after the user handed a document on and can no longer see it.</summary>
  public static string HandedOnNote(string title) =>
    string.Concat("You handed \u2018", title, "\u2019 on; you can no longer see it");

  /// <summary>The signed-in user's name on the account button ("Signed in" when it is unknown), or <c>null</c> while nobody is signed in.</summary>
  [ObservableProperty]
  public partial string? SignedInAs { get; private set; }

  /// <summary>The signed-in user's initials for the avatar (e.g. "U" for "user", "JD" for "jane.doe"), or <c>null</c> while nobody is signed in.</summary>
  [ObservableProperty]
  public partial string? UserInitials { get; private set; }

  /// <summary><c>true</c> while the sign-in window is open.</summary>
  [ObservableProperty]
  public partial bool IsSigningIn { get; private set; }

  /// <summary>Why the last sign-in failed, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasSignInError))]
  public partial string? SignInError { get; private set; }

  /// <summary><c>true</c> when <see cref="SignInError"/> is set.</summary>
  public bool HasSignInError => SignInError is not null;

  /// <summary>Returns the sentence shown for a status.</summary>
  /// <param name="status">The status, or <c>null</c> while checking.</param>
  /// <param name="apiBaseUrl">The API's base address.</param>
  public static string Describe(ApiStatus? status, string apiBaseUrl) => status switch
  {
    null => $"Checking the API at {apiBaseUrl}...",
    ApiStatus.Reachable => $"API reachable at {apiBaseUrl}.",
    ApiStatus.SignInRequired => $"API reachable at {apiBaseUrl} (sign-in required).",
    ApiStatus.Error => $"The API at {apiBaseUrl} answered with an error.",
    ApiStatus.Unreachable => $"The API at {apiBaseUrl} cannot be reached. Is it running?",
    _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown API status."),
  };

  /// <summary>Returns the text shown for a signed-in user: their name, or "Signed in" (UI-33).</summary>
  /// <param name="userName">The user's name, or <c>null</c> when unknown.</param>
  public static string DescribeSignedIn(string? userName) =>
    string.IsNullOrWhiteSpace(userName) ? "Signed in" : userName;

  /// <summary>
  /// Returns the avatar's capital letters for a user name: the first letters of its first two words
  /// (split on spaces, dots, dashes and underscores), or its first letter when it is one word.
  /// "?" when the name is blank.
  /// </summary>
  /// <param name="userName">The user's name, or <c>null</c> when unknown.</param>
  public static string Initials(string? userName)
  {
    if (string.IsNullOrWhiteSpace(userName))
    {
      return "?";
    }

    string[] words = userName.Split(InitialsSeparators, StringSplitOptions.RemoveEmptyEntries);
    if (words.Length == 0)
    {
      return "?";
    }

    string letters = words.Length >= 2 ? string.Concat(words[0][0], words[1][0]) : words[0][..1];
    return letters.ToUpperInvariant();
  }

  // Can run while an earlier check waits (the session ended), and then the newest answer counts. No CancellationToken
  // on purpose: the toolkit cancels the previous run's token when the command runs again, which would crash the app.
  [RelayCommand]
  private async Task CheckApiAsync()
  {
    int check = ++_apiCheck;
    IsChecking = true;
    Status = null;
    try
    {
      ApiStatus status = await _apiClient.ProbeAsync();
      if (check == _apiCheck)
      {
        Status = status;
      }
    }
    finally
    {
      if (check == _apiCheck)
      {
        IsChecking = false;
      }
    }
  }

  // The toolkit's default (no concurrent executions) disables the command while the window is open.
  [RelayCommand]
  private async Task SignInAsync(CancellationToken ct)
  {
    SignInError = null;
    IsSigningIn = true;
    try
    {
      await _authentication.SignInAsync(ct);
    }
    catch (SignInException ex)
    {
      SignInError = ex.Message;
      return;
    }
    catch (OperationCanceledException)
    {
      // The user closed the sign-in window: not an error.
      return;
    }
    finally
    {
      IsSigningIn = false;
      RefreshSignedIn();
    }

    await CheckApiAsync();

    // Show the user's documents right away.
    Search.Query = string.Empty;
    await Search.SearchCommand.ExecuteAsync(null);
  }

  /// <summary>
  /// Opens a search result's bundle in a document tab at the result's sheet, and activates it. Find
  /// in the document starts with the search's query (UI-18).
  /// </summary>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task OpenResultAsync(SearchResultItem? item) =>
    item is null || !IsSignedIn ? Task.CompletedTask : Documents.OpenAsync(item.BundleId, item.SheetId, Search.AnsweredQuery);

  /// <summary>
  /// Opens a document from the preview's Similar tab (SEARCH-19) in a document tab at its most similar page, and
  /// activates it. Find in the document starts empty: the search's query isn't why the document is listed.
  /// </summary>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task OpenSimilarAsync(SearchResultItem? item) =>
    item is null || !IsSignedIn ? Task.CompletedTask : Documents.OpenAsync(item.BundleId, item.SheetId);

  /// <summary>Opens a result's bundle at one of its matching pages (a page number in the row, UI-18).</summary>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task OpenMatchingPageAsync(MatchingPageLink? link) =>
    link is null || !IsSignedIn ? Task.CompletedTask : Documents.OpenAsync(link.BundleId, link.SheetId, Search.AnsweredQuery);

  /// <summary>
  /// Opens a search result's bundle in the beside pane, right of the main pane, so the results stay
  /// in view (Ctrl+Enter or a middle click on a row; UI-19).
  /// </summary>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task OpenResultBesideAsync(SearchResultItem? item) =>
    item is null || !IsSignedIn ? Task.CompletedTask : Documents.OpenAsync(item.BundleId, item.SheetId, Search.AnsweredQuery, DocumentPlacement.Beside);

  /// <summary>Opens a search result's bundle in a window of its own (Shift+Enter on a row, UI-31).</summary>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task OpenResultInNewWindowAsync(SearchResultItem? item) =>
    item is null || !IsSignedIn ? Task.CompletedTask : Documents.OpenAsync(item.BundleId, item.SheetId, Search.AnsweredQuery, DocumentPlacement.NewWindow);

  /// <summary>Opens the previewed bundle in a document tab at the page the preview shows, and activates it.</summary>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task OpenPreviewAsync() => OpenPreviewAtAsync(DocumentPlacement.Active);

  /// <summary>Opens the previewed bundle in the beside pane (the preview's Open beside, UI-19).</summary>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task OpenPreviewBesideAsync() => OpenPreviewAtAsync(DocumentPlacement.Beside);

  /// <summary>Opens the previewed bundle in a window of its own (the preview's New window, UI-19).</summary>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task OpenPreviewInNewWindowAsync() => OpenPreviewAtAsync(DocumentPlacement.NewWindow);

  private Task OpenPreviewAtAsync(DocumentPlacement placement) =>
    IsSignedIn && Search.Preview.BundleId is Guid bundleId && Search.Preview.CurrentSheetId is Guid sheetId
      ? Documents.OpenAsync(bundleId, sheetId, Search.AnsweredQuery, placement)
      : Task.CompletedTask;

  /// <summary>Shows Home (the rail's Home).</summary>
  [RelayCommand]
  private void ShowHome()
  {
    if (IsSignedIn)
    {
      ActiveArea = AppArea.Home;
    }
  }

  /// <summary>Shows the Processing screen (the rail's Processing, or the status bar's running uploads).</summary>
  [RelayCommand]
  private void ShowProcessing()
  {
    if (IsSignedIn)
    {
      ActiveArea = AppArea.Processing;
    }
  }

  /// <summary>Shows the Settings area (the rail's Admin) for a caller with <c>system.health</c>, <c>metadata.manage</c> or <c>access-tags.manage</c>.</summary>
  [RelayCommand]
  private void ShowSettings()
  {
    if (CanUseAdmin)
    {
      ActiveArea = AppArea.Settings;
    }
  }

  /// <summary>Shows the Preferences screen (the rail's Preferences), signed in or out: nothing on it needs the API.</summary>
  [RelayCommand]
  private void ShowPreferences() => ActiveArea = AppArea.Preferences;

  /// <summary>
  /// The top bar's theme switch (PREF-1): Light when the window shows dark now, otherwise Dark. Match system is chosen
  /// again only on the Preferences screen.
  /// </summary>
  /// <param name="shownDark"><c>true</c> when the window shows the dark theme now.</param>
  [RelayCommand]
  private void ToggleTheme(bool shownDark) => _preferences.Update(p => p with { Theme = ThemeToggle.Next(shownDark) });

  /// <summary>Shows Settings at System status (the status bar's problems badge).</summary>
  [RelayCommand]
  private void ShowSystemStatus()
  {
    if (CanViewSystemHealth)
    {
      Settings.Select(SettingsPage.SystemStatus);
      ActiveArea = AppArea.Settings;
    }
  }

  /// <summary>
  /// The rail's Search: goes to the search; when the search is already shown, it opens or closes the filter
  /// overlay (UI-38, UI-44).
  /// </summary>
  [RelayCommand]
  private void SearchOrFilters()
  {
    if (!IsRailSearchActive)
    {
      ShowSearch();
    }
    else if (CanUseDocuments)
    {
      Search.Filters.Panel.Toggle();
    }
  }

  /// <summary>Shows the dock with the search tab active, and leaves the filter panel as it is.</summary>
  [RelayCommand]
  private void ShowSearch()
  {
    ActiveArea = AppArea.Search;
    Documents.ActivateSearch();
  }

  /// <summary>Shows the dock with the last active document (the rail's Open).</summary>
  [RelayCommand]
  private void ShowOpenDocuments()
  {
    ActiveArea = AppArea.Search;
    Documents.ActivateLastDocument();
  }

  /// <summary>Leaves Home, the Processing screen, Settings or Preferences for the dock as it was (Escape). Returns <c>false</c> when none was shown.</summary>
  public bool LeaveProcessing()
  {
    if (!IsHomeShown && !IsProcessingShown && !IsSettingsShown && !IsPreferencesShown)
    {
      return false;
    }

    ActiveArea = AppArea.Search;
    return true;
  }

  // The upload list stays: it is a record of this session's uploads. Files still being processed
  // are no longer checked. No CancellationToken on purpose, as for CheckApiAsync: the menu can run this again while
  // an earlier revocation waits.
  [RelayCommand]
  private async Task SignOutAsync()
  {
    // The session is forgotten before SignOutAsync first waits; the revocation at the identity
    // provider then runs while the window already shows the signed-out state.
    Task signingOut = _authentication.SignOutAsync();
    Upload.StopPolling();
    RefreshSignedIn();
    Documents.CloseAll();
    StatusNote = null;
    Search.Clear();
    await CheckApiAsync();
    await signingOut;
  }

  private void OnSessionEnded(object? sender, EventArgs e)
  {
    if (_uiContext is null)
    {
      ShowSessionEnded();
    }
    else
    {
      _uiContext.Post(_ => ShowSessionEnded(), null);
    }
  }

  // The open documents close: their pages can no longer be fetched.
  private void ShowSessionEnded()
  {
    Upload.StopPolling();
    RefreshSignedIn();
    Documents.CloseAll();
    SignInError = SessionEndedMessage;
    CheckApiCommand.Execute(null);
  }

  private void RefreshSignedIn()
  {
    IsSignedIn = _authentication.IsSignedIn;
    SignedInAs = IsSignedIn ? DescribeSignedIn(_authentication.CurrentUser) : null;
    UserInitials = IsSignedIn ? Initials(_authentication.CurrentUser) : null;
    if (IsSignedIn)
    {
      SystemStatus.Start();
      Home.SetCaller(Profile?.PrincipalId, Profile?.DisplayName ?? _authentication.CurrentUser);
      UpdateAreaShown();
      Account.OnSignedIn();

      // Not awaited: the Admin rail turns on when the answer comes. Never faults.
      _ = LoadProfileAsync();

      // Not awaited either: the filter panel's types and tags appear when the lists arrive (POC-5). Never faults.
      _ = Search.Lists.LoadAsync();
      Search.RefreshUsedFilters();
    }
    else
    {
      SystemStatus.Stop();
      Home.Clear();
      Processing.Clear();
      Settings.Clear();
      Search.Lists.Clear();
      Search.ForgetUsedFilters();
      Search.DismissFilters();
      Profile = null;
      Account.Clear();

      // Preferences needs no sign-in, so it stays.
      if (!IsPreferencesShown)
      {
        ActiveArea = AppArea.Search;
      }
    }
  }

  // Asks who the caller is; without an answer the caller has no admin permissions.
  private async Task LoadProfileAsync()
  {
    try
    {
      UserProfile profile = await _apiClient.GetMeAsync();
      Profile = IsSignedIn ? profile : null;
    }
    catch (ScriniumApiException)
    {
      Profile = null;
    }
  }

  /// <summary>The search a click on Home started; for tests.</summary>
  public Task PendingHomeSearch { get; private set; } = Task.CompletedTask;

  /// <summary>Shows the search with an empty query and only the given filters, and runs it once (UI-23a).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="search"/> is null.</exception>
  public Task OpenFilteredSearchAsync(HomeSearch search)
  {
    ArgumentNullException.ThrowIfNull(search);
    if (!IsSignedIn)
    {
      return Task.CompletedTask;
    }

    ShowSearch();
    return Search.ShowFilteredAsync(filters =>
    {
      if (search is { From: DateOnly from, To: DateOnly to })
      {
        filters.SetUploadedRange(from, to);
      }

      if (search.TypeId is Guid typeId)
      {
        filters.AddDocumentTypeFilter(typeId, search.TypeName ?? string.Empty);
      }

      filters.RoutedToMe = search.RoutedToMe;
    });
  }

  // A document in Home's Recently added: opens like a search result, without a query to find in it.
  private void OnHomeDocumentRequested(object? sender, SearchResultItem item)
  {
    if (IsSignedIn)
    {
      ActiveArea = AppArea.Search;

      // The page loads in the background; the document shows its own errors.
      _ = Documents.OpenAsync(item.BundleId, item.SheetId);
    }
  }

  /// <summary>The search a tag chip in a document's inspector started; for tests.</summary>
  public Task PendingTagSearch { get; private set; } = Task.CompletedTask;

  // A tag chip in a document's inspector: Search opens filtered by that tag (POC-5).
  private void OnDocumentTagFilterRequested(object? sender, Metadata.TagChipItem tag)
  {
    if (!IsSignedIn)
    {
      return;
    }

    ShowSearch();
    PendingTagSearch = Search.ShowTagAsync(tag);
  }

  /// <summary>The search a value clicked in a document's inspector started; for tests.</summary>
  public Task PendingFilterSearch { get; private set; } = Task.CompletedTask;

  // A type, author or uploader in a document's inspector: Search shows with it added to the filters (UI-46); the document stays open.
  private void OnDocumentFilterRequested(object? sender, FilterLink link)
  {
    if (!IsSignedIn)
    {
      return;
    }

    ShowSearch();
    PendingFilterSearch = Search.ShowFilteredByAsync(link);
  }

  // A page's button that leads to the Processing screen, at the right tab.
  private void OnSettingsProcessingRequested(object? sender, Api.UploadListFilter filter)
  {
    if (!IsSignedIn)
    {
      return;
    }

    ActiveArea = AppArea.Processing;
    Processing.SelectFilterCommand.Execute(filter);
  }

  private void OnDocumentsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(DocumentWorkspaceViewModel.IsSearchActive))
    {
      OnPropertyChanged(nameof(IsRailSearchActive));
      OnPropertyChanged(nameof(IsRailOpenActive));
      if (!Documents.IsSearchActive)
      {
        Search.DismissFilters();
      }
    }
  }

  // The timeline's Open document: the dock comes back with the document at its first page.
  private void OnProcessingOpenRequested(object? sender, Api.UploadEntry entry)
  {
    if (!IsSignedIn)
    {
      return;
    }

    ActiveArea = AppArea.Search;

    // The page loads in the background; the document shows its own errors.
    _ = Documents.OpenAsync(entry.BundleId, entry.BundleId);
  }

  // Opened from a document or another screen: the results it filters come into view under it (UI-44).
  private void OnFilterPanelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(SidePanelState.IsOpen) && Search.Filters.Panel.IsOpen && !IsRailSearchActive)
    {
      ShowSearch();
    }
  }

  // A finished upload changed the index backlog: say so now rather than at the next poll. Home counts it too.
  private void OnUploadFinished(object? sender, UploadItem item)
  {
    _ = SystemStatus.RefreshIndexAsync();
    Home.OnUploadFinished();
  }
}