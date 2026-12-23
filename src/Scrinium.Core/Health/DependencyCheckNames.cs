namespace Scrinium.Core.Health;

/// <summary>The names of the dependency checks (ADMIN-1), shown to admins as they are.</summary>
public static class DependencyCheckNames
{
  /// <summary>The database answers <c>SELECT 1</c>.</summary>
  public const string PostgreSql = "PostgreSQL";

  /// <summary>The search cluster's health.</summary>
  public const string OpenSearch = "OpenSearch";

  /// <summary>Blob storage answers a read.</summary>
  public const string BlobStorage = "Blob storage";

  /// <summary>Tika answers <c>/version</c>.</summary>
  public const string Tika = "Tika";

  /// <summary>Gotenberg answers <c>/health</c>.</summary>
  public const string Gotenberg = "Gotenberg";

  /// <summary>The search index's mapping matches the code's (slice 2): otherwise a rebuild is needed.</summary>
  public const string IndexMapping = "Index mapping";

  /// <summary>The Worker's <c>LISTEN</c> connection is open, so new events are picked up at once.</summary>
  public const string OutboxListener = "Outbox listener";

  /// <summary>The prefix of an identity provider's check; the provider's name follows.</summary>
  public const string IdentityProviderPrefix = "Identity provider ";

  /// <summary>The tag of the checks <c>/health/ready</c> runs.</summary>
  public const string ReadyTag = "ready";

  /// <summary>The checks <c>/health/ready</c> needs: without them the API can't answer requests.</summary>
  public static IReadOnlySet<string> Readiness { get; } = new HashSet<string>(StringComparer.Ordinal) { PostgreSql, OpenSearch, BlobStorage };

  /// <summary>The check name of the identity provider called <paramref name="providerName"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="providerName"/> is blank.</exception>
  public static string IdentityProvider(string providerName)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
    return IdentityProviderPrefix + providerName;
  }
}