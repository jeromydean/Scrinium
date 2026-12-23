using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Tests;

/// <summary>Search index rebuilds in a chosen state, built through the entity's own transitions.</summary>
public static class TestRebuilds
{
  /// <summary>When the test rebuilds were requested.</summary>
  public static readonly DateTime RequestedAt = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);

  /// <summary>A rebuild with 2 shards and 1 replica in <paramref name="state"/>, building into <paramref name="target"/> from building on.</summary>
  public static SearchIndexRebuild InState(SearchIndexRebuildState state, string? target = "scrinium-20261223100000", long total = 0)
  {
    SearchIndexRebuild rebuild = SearchIndexRebuild.Request(Identity.FromGuid(Guid.NewGuid()), 2, 1, "1s", Identity.FromGuid(Guid.NewGuid()), RequestedAt);
    if (state is SearchIndexRebuildState.Building or SearchIndexRebuildState.Finishing)
    {
      rebuild.StartBuilding(target ?? "scrinium-20261223100000", total, RequestedAt.AddSeconds(1));
    }

    if (state == SearchIndexRebuildState.Finishing)
    {
      rebuild.StartFinishing();
    }

    return rebuild;
  }
}