namespace Scrinium.Client.Authentication;

/// <summary>
/// Keeps the session in memory only, so every app start needs a new sign-in. A session whose access
/// token has expired counts as gone unless it has a refresh token.
/// </summary>
public sealed class InMemoryTokenStore : ITokenStore
{
  private readonly TimeProvider _timeProvider;

  // Read by HTTP handlers on other threads; a reference write is atomic.
  private volatile TokenSession? _session;

  public InMemoryTokenStore(TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(timeProvider);
    _timeProvider = timeProvider;
  }

  public TokenSession? Current
  {
    get
    {
      TokenSession? session = _session;
      if (session is { RefreshToken: null, ExpiresAt: { } expiresAt } && _timeProvider.GetUtcNow() >= expiresAt)
      {
        return null;
      }

      return session;
    }
  }

  public void Save(TokenSession session)
  {
    ArgumentNullException.ThrowIfNull(session);
    _session = session;
  }

  public bool Replace(TokenSession expected, TokenSession? replacement)
  {
    ArgumentNullException.ThrowIfNull(expected);
    return ReferenceEquals(Interlocked.CompareExchange(ref _session, replacement, expected), expected);
  }

  public void Clear()
  {
    _session = null;
  }
}