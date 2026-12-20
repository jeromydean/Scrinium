using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public class SolrDocumentIdsTests
{
  private static readonly Identity BundleId = new(Guid.Parse("11111111-2222-3333-4444-555555555555"));
  private static readonly Identity SheetId = new(Guid.Parse("66666666-7777-8888-9999-000000000000"));

  [Fact]
  public void ForSheet_Ids_PrefixesTheBundleIdForCompositeIdRouting()
  {
    Assert.Equal("11111111-2222-3333-4444-555555555555!66666666-7777-8888-9999-000000000000", SolrDocumentIds.ForSheet(BundleId, SheetId));
  }

  [Fact]
  public void ForSheet_Key_EqualsTheTwoIdForm()
  {
    Assert.Equal(SolrDocumentIds.ForSheet(BundleId, SheetId), SolrDocumentIds.ForSheet(new SheetDocumentKey(BundleId, SheetId)));
  }

  [Fact]
  public void ForBundle_Id_SharesThePrefixOfItsSheets()
  {
    Assert.Equal("11111111-2222-3333-4444-555555555555!bundle", SolrDocumentIds.ForBundle(BundleId));
  }

  [Fact]
  public void ForSheet_NullId_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => SolrDocumentIds.ForSheet(BundleId, null!));
  }
}