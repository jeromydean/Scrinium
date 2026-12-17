namespace Scrinium.Client.Authentication;

/// <summary>
/// Keeps the session in memory only, so every app start needs a new sign-in. A session whose token
/// has expired counts as gone.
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
      if (session?.ExpiresAt is { } expiresAt && _timeProvider.GetUtcNow() >= expiresAt)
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

  public void Clear()
  {
    _session = null;
  }
}