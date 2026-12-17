namespace Scrinium.Client.Authentication;

/// <summary>Runs <see cref="ISignInFlow"/> and keeps its result in <see cref="ITokenStore"/>.</summary>
public sealed class AuthenticationService : IAuthenticationService
{
  private readonly ISignInFlow _signInFlow;
  private readonly ITokenStore _tokenStore;
  private readonly TimeProvider _timeProvider;

  public AuthenticationService(ISignInFlow signInFlow, ITokenStore tokenStore, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(signInFlow);
    ArgumentNullException.ThrowIfNull(tokenStore);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _signInFlow = signInFlow;
    _tokenStore = tokenStore;
    _timeProvider = timeProvider;
  }

  public event EventHandler? SignedInChanged;

  public bool IsSignedIn => _tokenStore.Current is not null;

  public string? CurrentUser => _tokenStore.Current?.UserName;

  public async Task SignInAsync(CancellationToken ct = default)
  {
    SignInResult result = await _signInFlow.SignInAsync(ct);

    DateTimeOffset? expiresAt = result.ExpiresIn is { } lifetime ? _timeProvider.GetUtcNow() + lifetime : null;
    _tokenStore.Save(new TokenSession(result.AccessToken, expiresAt, IdTokenClaims.ReadPreferredUsername(result.IdToken)));
    SignedInChanged?.Invoke(this, EventArgs.Empty);
  }

  public void SignOut()
  {
    _tokenStore.Clear();
    SignedInChanged?.Invoke(this, EventArgs.Empty);
  }
}