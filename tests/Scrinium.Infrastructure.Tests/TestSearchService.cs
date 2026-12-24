using Scrinium.Core.Search;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

// The real search service with an activity window of its own (ADMIN-4), which these tests don't read.
internal static class TestSearchService
{
  public static OpenSearchSearchService Create(HttpClient client, string indexName) =>
    new(client, indexName, new SearchActivity(TimeProvider.System, new TestMeterFactory()), TimeProvider.System);
}