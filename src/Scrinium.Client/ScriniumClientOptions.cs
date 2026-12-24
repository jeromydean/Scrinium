namespace Scrinium.Client;

/// <summary>Settings of the Scrinium client.</summary>
public sealed class ScriniumClientOptions
{
  /// <summary>The API address of the <c>http</c> launch profile, used when none is given.</summary>
  public static readonly Uri DefaultApiBaseUrl = new("http://localhost:5233/");

  /// <summary>
  /// The dev Keycloak realm, the same as the API's <c>Authentication:Jwt:Authority</c>. It must be
  /// written exactly as the server names its issuer (<c>localhost</c>, not <c>127.0.0.1</c>).
  /// </summary>
  public static readonly Uri DefaultAuthority = new("http://localhost:8180/realms/scrinium");

  /// <summary>The public Keycloak client the desktop app signs in with.</summary>
  public const string DefaultClientId = "scrinium-desktop";

  /// <summary>
  /// Where the identity provider sends the user back. Nothing listens there: the sign-in window
  /// stops at this address and reads the result from it.
  /// </summary>
  public static readonly Uri DefaultRedirectUri = new("http://127.0.0.1/signin-callback");

  /// <summary>Where the Help menu's User guide leads when no other address is set (HELP-1): the project's README.</summary>
  public static readonly Uri DefaultUserGuideUrl = new("https://github.com/jeromydean/Scrinium#readme");

  /// <summary>
  /// Where the desktop app keeps its choices on this machine when no other file is given (UI-30):
  /// <c>Scrinium/desktop-preferences.json</c> under the user's local app data folder (<c>%LOCALAPPDATA%</c> on
  /// Windows, <c>~/.local/share</c> on Linux).
  /// </summary>
  public static string DefaultPreferencesFilePath { get; } =
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Scrinium", "desktop-preferences.json");

  /// <summary>The API's base address; always ends with <c>/</c>.</summary>
  public Uri ApiBaseUrl { get; set; } = DefaultApiBaseUrl;

  /// <summary>The OpenID Connect issuer to sign in at.</summary>
  public Uri Authority { get; set; } = DefaultAuthority;

  /// <summary>The OAuth client id.</summary>
  public string ClientId { get; set; } = DefaultClientId;

  /// <summary>The redirect URI registered for <see cref="ClientId"/>.</summary>
  public Uri RedirectUri { get; set; } = DefaultRedirectUri;

  /// <summary>
  /// <c>true</c> to hide the planned parts the app otherwise shows disabled (UI-28), e.g. for demos and
  /// clean screenshots. Off by default.
  /// </summary>
  public bool HidePlanned { get; set; }

  /// <summary>Where the Help menu's User guide leads (HELP-1).</summary>
  public Uri UserGuideUrl { get; set; } = DefaultUserGuideUrl;

  /// <summary>The file the desktop app keeps its choices on this machine in (UI-30).</summary>
  public string PreferencesFilePath { get; set; } = DefaultPreferencesFilePath;
}