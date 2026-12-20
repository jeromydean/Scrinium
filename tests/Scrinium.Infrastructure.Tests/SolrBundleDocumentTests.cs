using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public class SolrBundleDocumentTests
{
  private static readonly DateTimeOffset CreatedAt = new(2026, 12, 20, 9, 0, 0, TimeSpan.FromHours(1));

  [Fact]
  public void From_Bundle_HasIdTypeNumberCreationTimeAndTokens()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 10423, CreatedAt, "alice");
    bundle.SetAllowedAccessTokens(["user_1", "role_x"]);

    Dictionary<string, object> doc = SolrBundleDocument.From(bundle);

    Assert.Equal(bundle.Id.Value + "!bundle", doc["id"]);
    Assert.Equal("bundle", doc["doc_type"]);
    Assert.Equal(bundle.Id.Value.ToString(), doc["bundle_id"]);
    Assert.Equal(10423L, doc["doc_number"]);
    Assert.Equal("2026-12-20T08:00:00.000Z", doc["created_at"]);
    Assert.Equal(["user_1", "role_x"], Assert.IsType<string[]>(doc["allowed_access_tokens"]));
    Assert.Equal(6, doc.Count);
  }

  [Fact]
  public void From_BundleWithoutTokens_IndexesAnEmptyTokenList()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, CreatedAt, "alice");

    Dictionary<string, object> doc = SolrBundleDocument.From(bundle);

    Assert.Empty(Assert.IsType<string[]>(doc["allowed_access_tokens"]));
  }

  [Fact]
  public void From_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SolrBundleDocument.From(null!)); // null! tests the guard.
  }
}