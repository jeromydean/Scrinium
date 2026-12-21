using Scrinium.Core.Security;
using Scrinium.Infrastructure.Search.Solr;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Solr;

namespace Scrinium.SearchBenchmark.Queries;

/// <summary>
/// Builds each variant's ACL filter. Every token and container id is quoted through
/// <see cref="SolrQuery"/>; the rest is fixed text. Under B and D a bundle's own tokens replace its
/// container's (review question 3), so a sheet of an overridden bundle matches only by
/// <see cref="BenchFields.OverrideTokens"/>.
/// </summary>
public static class AclFilters
{
  /// <summary>The parameter holding variant D's container-token query.</summary>
  public const string ContainerTokensParameter = "aclc";

  private const string NotOverridden = " AND -" + BenchFields.Override + ":true)";

  private const string ContainerJoin = "({!join from=" + BenchFields.ContainerId + " to=" + BenchFields.ContainerId
    + " v=$" + ContainerTokensParameter + "}" + NotOverridden;

  /// <summary>
  /// Builds the filter of <paramref name="variant"/> for a user with <paramref name="tokens"/>, or
  /// <c>null</c> when there are no usable tokens (the search then fails closed, as in production).
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException">The variant is unknown.</exception>
  public static AclFilter? Build(AclVariant variant, BenchWorld world, IReadOnlyCollection<string> tokens)
  {
    ArgumentNullException.ThrowIfNull(world);
    ArgumentNullException.ThrowIfNull(tokens);

    string? overrides = SolrQuery.BuildAnyOfFilter(BenchFields.OverrideTokens, tokens);
    if (overrides is null)
    {
      return null;
    }

    switch (variant)
    {
      case AclVariant.BundleJoin:
        return Plain(SolrQuery.BuildBundleAccessFilter(tokens));
      case AclVariant.SheetTokens:
        return Plain(SolrQuery.BuildAnyOfFilter(BenchFields.SheetTokens, tokens));
      case AclVariant.ContainerIds:
        string? containers = SolrQuery.BuildAnyOfFilter(BenchFields.ContainerId, world.GrantingContainers(tokens).Select(c => c.Id));
        return Plain(containers is null ? overrides : "(" + containers + NotOverridden + " OR " + overrides);
      case AclVariant.ContainerJoin:
        string containerTokens = SolrQuery.BuildAnyOfFilter(BenchFields.ContainerTokens, tokens) ?? throw new InvalidOperationException("Tokens vanished.");
        return new AclFilter(ContainerJoin + " OR " + overrides, [new(ContainerTokensParameter, containerTokens)]);
      case AclVariant.SheetTokensCached:
        return Plain(BuildCachedFilter(BenchFields.SheetTokens, tokens));
      case AclVariant.ContainerIdsCached:
        string cachedOverrides = BuildCached(BenchFields.OverrideTokens, tokens);
        List<string> ids = world.GrantingContainers(tokens).Select(c => c.Id).ToList();
        if (ids.Count == 0)
        {
          return Plain(NoTopLevelCache + cachedOverrides);
        }

        string cachedContainers = string.Join(" OR ", ids.Select(id => CachedClause(BenchFields.ContainerId, id)));
        return Plain(NoTopLevelCache + "((" + cachedContainers + ") AND -filter(" + BenchFields.Override + ":true)) OR " + cachedOverrides);
      default:
        throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unknown variant.");
    }
  }

  /// <summary>
  /// Builds <c>filter(field:"g1") OR filter(field:"g2") OR field:"user_x"</c>: each group token is a
  /// clause Solr caches on its own (shared by every user holding it), the user tokens are matched per
  /// request. Starts with <c>{!cache=false}</c> so the whole, per-user filter doesn't push the shared
  /// clauses out of the filter cache.
  /// </summary>
  /// <exception cref="ArgumentException">There are no usable tokens.</exception>
  public static string BuildCachedFilter(string field, IReadOnlyCollection<string> tokens) => NoTopLevelCache + BuildCached(field, tokens);

  private const string NoTopLevelCache = "{!cache=false}";

  private static string BuildCached(string field, IReadOnlyCollection<string> tokens)
  {
    List<string> usable = tokens.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.Ordinal).ToList();
    if (usable.Count == 0)
    {
      throw new ArgumentException("At least one token is required.", nameof(tokens));
    }

    IEnumerable<string> clauses = usable.Select(t => t.StartsWith(AccessTokens.UserPrefix, StringComparison.Ordinal)
      ? field + ":" + SolrQuery.Quote(t)
      : CachedClause(field, t));
    return string.Join(" OR ", clauses);
  }

  private static string CachedClause(string field, string value) => "filter(" + field + ":" + SolrQuery.Quote(value) + ")";

  private static AclFilter? Plain(string? filter) => filter is null ? null : new AclFilter(filter, []);
}