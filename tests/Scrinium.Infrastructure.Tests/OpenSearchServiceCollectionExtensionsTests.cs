using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public class OpenSearchServiceCollectionExtensionsTests
{
  [Fact]
  public void Read_OnlyBaseUrl_UsesTheDefaults()
  {
    OpenSearchOptions options = OpenSearchServiceCollectionExtensions.Read(Configuration(new() { ["Search:OpenSearch:BaseUrl"] = "http://node:9200/" }));

    Assert.Equal("http://node:9200/", options.BaseUrl);
    Assert.Equal("scrinium", options.Index);
    Assert.Equal(1, options.Shards);
    Assert.Equal(0, options.Replicas);
  }

  [Fact]
  public void Read_AllValues_AreTaken()
  {
    OpenSearchOptions options = OpenSearchServiceCollectionExtensions.Read(Configuration(new()
    {
      ["Search:OpenSearch:BaseUrl"] = "http://node:9200/",
      ["Search:OpenSearch:Index"] = "docs",
      ["Search:OpenSearch:Shards"] = "3",
      ["Search:OpenSearch:Replicas"] = "1",
    }));

    Assert.Equal("docs", options.Index);
    Assert.Equal(3, options.Shards);
    Assert.Equal(1, options.Replicas);
  }

  [Theory]
  [InlineData(null, null, null)]
  [InlineData("http://node:9200/", "0", null)]
  [InlineData("http://node:9200/", null, "-1")]
  [InlineData("http://node:9200/", "two", null)]
  public void Read_MissingUrlOrBadNumbers_ThrowsInvalidOperationException(string? baseUrl, string? shards, string? replicas)
  {
    IConfiguration configuration = Configuration(new()
    {
      ["Search:OpenSearch:BaseUrl"] = baseUrl,
      ["Search:OpenSearch:Shards"] = shards,
      ["Search:OpenSearch:Replicas"] = replicas,
    });

    Assert.Throws<InvalidOperationException>(() => OpenSearchServiceCollectionExtensions.Read(configuration));
  }

  [Fact]
  public void AddOpenSearch_WithIndexInitializer_ResolvesBothOpenSearchImplementations()
  {
    ServiceCollection services = new();
    services.AddOpenSearch(Configuration(new() { ["Search:OpenSearch:BaseUrl"] = "http://node:9200/" }), withIndexInitializer: true);

    using (ServiceProvider provider = services.BuildServiceProvider())
    {
      Assert.IsType<OpenSearchSearchService>(provider.GetRequiredService<ISearchService>());
      Assert.IsType<OpenSearchIndexInitializer>(provider.GetRequiredService<ISearchSchemaInitializer>());
    }
  }

  [Fact]
  public void AddOpenSearch_WithoutIndexInitializer_RegistersNoInitializer()
  {
    ServiceCollection services = new();
    services.AddOpenSearch(Configuration(new() { ["Search:OpenSearch:BaseUrl"] = "http://node:9200/" }));

    using (ServiceProvider provider = services.BuildServiceProvider())
    {
      Assert.Null(provider.GetService<ISearchSchemaInitializer>());
    }
  }

  [Fact]
  public void AddOpenSearch_SearchActivity_IsOneSharedInstance()
  {
    ServiceCollection services = new();
    services.AddOpenSearch(Configuration(new() { ["Search:OpenSearch:BaseUrl"] = "http://node:9200/" }));

    using (ServiceProvider provider = services.BuildServiceProvider())
    {
      Assert.IsType<OpenSearchSearchService>(provider.GetRequiredService<ISearchService>());
      Assert.Same(provider.GetRequiredService<SearchActivity>(), Assert.Single(provider.GetServices<SearchActivity>()));
    }
  }

  private static IConfiguration Configuration(Dictionary<string, string?> values) =>
    new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}