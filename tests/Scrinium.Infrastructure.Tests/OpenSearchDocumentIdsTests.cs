using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public class OpenSearchDocumentIdsTests
{
  private static readonly Identity BundleId = new(Guid.Parse("11111111-2222-3333-4444-555555555555"));
  private static readonly Identity SheetId = new(Guid.Parse("66666666-7777-8888-9999-000000000000"));

  [Fact]
  public void ForSheet_Ids_PrefixesTheBundleId()
  {
    Assert.Equal("11111111-2222-3333-4444-555555555555!66666666-7777-8888-9999-000000000000", OpenSearchDocumentIds.ForSheet(BundleId, SheetId));
  }

  [Fact]
  public void ForSheet_Key_EqualsTheTwoIdForm()
  {
    Assert.Equal(OpenSearchDocumentIds.ForSheet(BundleId, SheetId), OpenSearchDocumentIds.ForSheet(new SheetDocumentKey(BundleId, SheetId)));
  }

  [Fact]
  public void ForBundle_Id_IsTheBundleIdAndAFixedSuffix()
  {
    Assert.Equal("11111111-2222-3333-4444-555555555555!bundle", OpenSearchDocumentIds.ForBundle(BundleId));
  }

  [Fact]
  public void ForSheet_NullId_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => OpenSearchDocumentIds.ForSheet(BundleId, null!));
    Assert.Throws<ArgumentNullException>(() => OpenSearchDocumentIds.ForBundle(null!));
  }
}