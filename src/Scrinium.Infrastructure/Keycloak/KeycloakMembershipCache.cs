using System.Collections.Concurrent;
using Scrinium.Core.Security;

namespace Scrinium.Infrastructure.Keycloak;

/// <summary>
/// Remembers Keycloak answers for the typed client, which is created per use: each user's groups for
/// <see cref="GroupsLifetime"/>, and the membership client's access token until shortly before it expires.
/// Register as a singleton.
/// </summary>
public sealed class KeycloakMembershipCache
{
  /// <summary>How long a user's groups are reused before Keycloak is asked again.</summary>
  public static readonly TimeSpan GroupsLifetime = TimeSpan.FromSeconds(60);

  private readonly ConcurrentDictionary<(string Issuer, string UserId), Entry<IReadOnlyList<ExternalGroup>>> _groups = new();
  private readonly ConcurrentDictionary<(string Issuer, string ClientId), Entry<string>> _tokens = new();
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the cache.</summary>
  public KeycloakMembershipCache(TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(timeProvider);
    _timeProvider = timeProvider;
  }

  /// <summary>Returns the cached groups of a user, or <c>null</c> when there are none or they are too old.</summary>
  public IReadOnlyList<ExternalGroup>? FindGroups(string issuer, string userId) => Find(_groups, (issuer, userId));

  /// <summary>Remembers a user's groups for <see cref="GroupsLifetime"/>.</summary>
  public void SetGroups(string issuer, string userId, IReadOnlyList<ExternalGroup> groups)
  {
    ArgumentNullException.ThrowIfNull(groups);
    _groups[(issuer, userId)] = new Entry<IReadOnlyList<ExternalGroup>>(groups, _timeProvider.GetUtcNow() + GroupsLifetime);
  }

  /// <summary>Returns the membership client's cached access token, or <c>null</c>.</summary>
  public string? FindToken(string issuer, string clientId) => Find(_tokens, (issuer, clientId));

  /// <summary>Remembers the membership client's access token until <paramref name="lifetime"/> has passed.</summary>
  public void SetToken(string issuer, string clientId, string token, TimeSpan lifetime)
  {
    ArgumentException.ThrowIfNullOrEmpty(token);
    _tokens[(issuer, clientId)] = new Entry<string>(token, _timeProvider.GetUtcNow() + lifetime);
  }

  /// <summary>Forgets the membership client's token (Keycloak refused it).</summary>
  public void ForgetToken(string issuer, string clientId) => _tokens.TryRemove((issuer, clientId), out _);

  private T? Find<TKey, T>(ConcurrentDictionary<TKey, Entry<T>> entries, TKey key)
    where TKey : notnull
    where T : class
  {
    if (entries.TryGetValue(key, out Entry<T>? entry) && entry.Until > _timeProvider.GetUtcNow())
    {
      return entry.Value;
    }

    return null;
  }

  private sealed record Entry<T>(T Value, DateTimeOffset Until);
}