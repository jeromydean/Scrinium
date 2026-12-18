using Avalonia.Controls;
using Avalonia.Controls.OAuth2;
using Avalonia.Controls.OAuth2.MetadataClient;
using Microsoft.Extensions.Options;
using Scrinium.Client;
using Scrinium.Client.Authentication;

namespace Scrinium.Desktop.Authentication;

/// <summary>
/// Signs in with Authorization Code and PKCE in an in-app web dialog from
/// <c>Avalonia.Controls.WebView</c> (WebView2 on Windows, WebKitGTK on Linux); no system browser.
/// The dialog stops at the redirect URI and returns it, so nothing has to listen there.
/// </summary>
public sealed class WebViewSignInFlow : ISignInFlow
{
  /// <summary>The named <see cref="HttpClient"/> for discovery and the token request (no bearer token).</summary>
  public const string HttpClientName = OidcTokenClient.HttpClientName;

  private const string Scope = "openid profile";

  private readonly IHttpClientFactory _httpClientFactory;
  private readonly ScriniumClientOptions _options;
  private readonly Func<TopLevel?> _findOwner;

  /// <param name="httpClientFactory">Creates the <see cref="HttpClientName"/> client.</param>
  /// <param name="options">The authority, client id and redirect URI.</param>
  /// <param name="findOwner">Returns the window that owns the sign-in dialog, looked up at sign-in time.</param>
  public WebViewSignInFlow(IHttpClientFactory httpClientFactory, IOptions<ScriniumClientOptions> options, Func<TopLevel?> findOwner)
  {
    ArgumentNullException.ThrowIfNull(httpClientFactory);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(findOwner);
    _httpClientFactory = httpClientFactory;
    _options = options.Value;
    _findOwner = findOwner;
  }

  public async Task<SignInResult> SignInAsync(CancellationToken ct = default)
  {
    TopLevel owner = _findOwner() ?? throw new SignInException("The sign-in window can't be opened: the main window isn't shown.");
    HttpClient httpClient = _httpClientFactory.CreateClient(HttpClientName);
    try
    {
      AuthorizationCodePkceSession session = await AuthorizationCodePkceSession.CreateAsync(
        _options.Authority.ToString(),
        _options.ClientId,
        _options.RedirectUri.ToString(),
        Scope,
        httpClient: httpClient,
        cancellationToken: ct);

      WebAuthenticatorOptions options = CreateDialogOptions(session);

      // The broker takes no CancellationToken; closing the dialog cancels it.
      WebAuthenticationResult result = await WebAuthenticationBroker.AuthenticateAsync(owner, options);
      ct.ThrowIfCancellationRequested();

      OAuth2TokenResponse tokens = await session.ExchangeCodeAsync(result, httpClient: httpClient, cancellationToken: ct);
      return ToResult(tokens);
    }
    catch (Exception ex) when (ToSignInException(ex) is { } signInException)
    {
      throw signInException;
    }
  }

  private static WebAuthenticatorOptions CreateDialogOptions(AuthorizationCodePkceSession session)
  {
    // The in-app dialog exists on these desktop platforms only (WebView2, WebKitGTK, WKWebView).
    if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
    {
      // NonPersistent: every sign-in starts with a fresh session, so "Sign out" really signs out.
      return new WebAuthenticatorOptions(session.AuthorizationUri, session.RedirectUri)
      {
        Mode = WebAuthenticatorMode.NativeWebDialog,
        NonPersistent = true,
      };
    }

    throw new SignInException("The sign-in window can't be opened on this platform.");
  }

  /// <summary>
  /// Turns a failure of the package or the network into a <see cref="SignInException"/> with a
  /// sentence for the user. Returns <c>null</c> for exceptions that pass through unchanged: a
  /// cancellation (the dialog was closed) and an existing <see cref="SignInException"/>.
  /// </summary>
  /// <param name="exception">The failure.</param>
  public static SignInException? ToSignInException(Exception exception)
  {
    ArgumentNullException.ThrowIfNull(exception);

    return exception switch
    {
      SignInException => null,
      // HttpClient reports its timeout as a cancellation with a TimeoutException inside.
      OperationCanceledException { InnerException: TimeoutException } => new SignInException("Keycloak can't be reached.", exception),
      OperationCanceledException => null,
      HttpRequestException => new SignInException("Keycloak can't be reached.", exception),
      InvalidOperationException or ArgumentException => new SignInException($"Sign-in failed: {exception.Message}", exception),
      _ => new SignInException($"The sign-in window can't be opened: {exception.Message}", exception),
    };
  }

  /// <summary>Maps the token response, including the refresh token; fails when it has no access token.</summary>
  /// <param name="tokens">The token endpoint's response.</param>
  public static SignInResult ToResult(OAuth2TokenResponse tokens)
  {
    ArgumentNullException.ThrowIfNull(tokens);

    if (string.IsNullOrEmpty(tokens.AccessToken))
    {
      throw new SignInException("Sign-in failed: the server returned no access token.");
    }

    TimeSpan? expiresIn = tokens.ExpiresIn is { } seconds ? TimeSpan.FromSeconds(seconds) : null;
    return new SignInResult(tokens.AccessToken, expiresIn, tokens.IdToken, tokens.RefreshToken);
  }
}