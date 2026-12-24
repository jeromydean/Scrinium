using Microsoft.Extensions.Logging;

namespace Scrinium.Client.Authentication;

/// <summary>
/// Runs <see cref="ISignInFlow"/>, keeps its result in <see cref="ITokenStore"/>, renews the access
/// token with the refresh token when an API call needs it (no timer, so it also works after sleep),
/// and revokes the refresh token at sign-out.
/// </summary>
public sealed partial class AuthenticationService : IAuthenticationService, IAccessTokenSource
{
  /// <summary>A token that expires within this time is renewed before it is sent.</summary>
  public static readonly TimeSpan RenewalMargin = TimeSpan.FromSeconds(60);

  private readonly ISignInFlow _signInFlow;
  private readonly ITokenStore _tokenStore;
  private readonly ITokenClient _tokenClient;
  private readonly TimeProvider _timeProvider;
  private readonly ILogger<AuthenticationService> _logger;

  // Concurrent API calls (e.g. 4 thumbnail downloads) share one renewal.
  private readonly Lock _renewalGate = new();
  private Task<RenewalResult>? _renewal;

  public AuthenticationService(
    ISignInFlow signInFlow,
    ITokenStore tokenStore,
    ITokenClient tokenClient,
    TimeProvider timeProvider,
    ILogger<AuthenticationService> logger)
  {
    ArgumentNullException.ThrowIfNull(signInFlow);
    ArgumentNullException.ThrowIfNull(tokenStore);
    ArgumentNullException.ThrowIfNull(tokenClient);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(logger);
    _signInFlow = signInFlow;
    _tokenStore = tokenStore;
    _tokenClient = tokenClient;
    _timeProvider = timeProvider;
    _logger = logger;
  }

  public event EventHandler? SignedInChanged;

  public event EventHandler? SessionEnded;

  public bool IsSignedIn => _tokenStore.Current is not null;

  public string? CurrentUser => _tokenStore.Current?.UserName;

  public DateTimeOffset? SessionEndsAt => _tokenStore.Current?.RefreshExpiresAt;

  public async Task SignInAsync(CancellationToken ct = default)
  {
    SignInResult result = await _signInFlow.SignInAsync(ct);

    _tokenStore.Save(new TokenSession(
      result.AccessToken,
      ExpiresAt(result.ExpiresIn),
      IdTokenClaims.ReadPreferredUsername(result.IdToken),
      result.RefreshToken,
      JwtExpiry.Read(result.RefreshToken)));
    SignedInChanged?.Invoke(this, EventArgs.Empty);
  }

  public async Task SignOutAsync(CancellationToken ct = default)
  {
    string? refreshToken = _tokenStore.Current?.RefreshToken;

    // The app forgets the session before asking the identity provider, so the UI never waits for the network.
    _tokenStore.Clear();
    SignedInChanged?.Invoke(this, EventArgs.Empty);

    if (refreshToken is not null)
    {
      // Best effort: the client logs a failure, and the token is already forgotten here.
      await _tokenClient.RevokeAsync(refreshToken, ct);
    }
  }

  public async Task<string?> GetAccessTokenAsync(CancellationToken ct = default)
  {
    TokenSession? session = _tokenStore.Current;
    if (session is null)
    {
      return null;
    }

    if (!NeedsRenewal(session) || session.RefreshToken is null)
    {
      return UsableToken(session);
    }

    RenewalResult result = await StartOrJoinRenewal(session, session.RefreshToken).WaitAsync(ct);
    return result.UsableToken;
  }

  public async Task<bool> RenewAsync(CancellationToken ct = default)
  {
    TokenSession? session = _tokenStore.Current;
    if (session?.RefreshToken is null)
    {
      return false;
    }

    RenewalResult result = await StartOrJoinRenewal(session, session.RefreshToken).WaitAsync(ct);
    return result.IsRenewed;
  }

  private Task<RenewalResult> StartOrJoinRenewal(TokenSession session, string refreshToken)
  {
    lock (_renewalGate)
    {
      if (_renewal is null || _renewal.IsCompleted)
      {
        // Not cancelled by a caller's token: other calls may be waiting for the same renewal.
        _renewal = RenewSessionAsync(session, refreshToken);
      }

      return _renewal;
    }
  }

  private async Task<RenewalResult> RenewSessionAsync(TokenSession session, string refreshToken)
  {
    TokenRefreshResult result = await _tokenClient.RefreshAsync(refreshToken, CancellationToken.None);

    switch (result.Outcome)
    {
      case TokenRefreshOutcome.Renewed when result.Tokens is { } tokens:
        // Keycloak sends a new refresh token, whose expiry is the session's new idle limit.
        TokenSession renewed = new(
          tokens.AccessToken,
          ExpiresAt(tokens.ExpiresIn),
          IdTokenClaims.ReadPreferredUsername(tokens.IdToken) ?? session.UserName,
          tokens.RefreshToken ?? refreshToken,
          tokens.RefreshToken is null ? session.RefreshExpiresAt : JwtExpiry.Read(tokens.RefreshToken));

        // A sign-out or a new sign-in during the renewal wins over its result.
        return _tokenStore.Replace(session, renewed)
          ? new RenewalResult(renewed.AccessToken, true)
          : new RenewalResult(UsableToken(_tokenStore.Current), false);

      case TokenRefreshOutcome.SessionEnded:
        if (_tokenStore.Replace(session, null))
        {
          LogSessionEnded(_logger);
          SignedInChanged?.Invoke(this, EventArgs.Empty);
          SessionEnded?.Invoke(this, EventArgs.Empty);
          return new RenewalResult(null, false);
        }

        return new RenewalResult(UsableToken(_tokenStore.Current), false);

      default:
        // Transient: keep the session and try again on the next call.
        return new RenewalResult(UsableToken(_tokenStore.Current), false);
    }
  }

  private DateTimeOffset? ExpiresAt(TimeSpan? expiresIn) => expiresIn is { } lifetime ? _timeProvider.GetUtcNow() + lifetime : null;

  private bool NeedsRenewal(TokenSession session) =>
    session.ExpiresAt is { } expiresAt && _timeProvider.GetUtcNow() >= expiresAt - RenewalMargin;

  private string? UsableToken(TokenSession? session) =>
    session is null || (session.ExpiresAt is { } expiresAt && _timeProvider.GetUtcNow() >= expiresAt) ? null : session.AccessToken;

  [LoggerMessage(Level = LogLevel.Information, Message = "The session has ended; the user must sign in again")]
  private static partial void LogSessionEnded(ILogger logger);

  // The token to send now (null for none), and whether this renewal stored a new one.
  private sealed record RenewalResult(string? UsableToken, bool IsRenewed);
}