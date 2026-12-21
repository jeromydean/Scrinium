using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;

namespace Scrinium.Core.Tests;

public class RenderRequestTests
{
  [Fact]
  public void AtUpload_IsEveryPagesThumbnailAndPageWithoutPreview()
  {
    RenderRequest request = RenderRequest.AtUpload;

    Assert.Null(request.SourceIndexes);
    Assert.True(request.Includes(RenditionKind.Thumbnail));
    Assert.True(request.Includes(RenditionKind.Page));
    Assert.False(request.Includes(RenditionKind.Preview));
  }

  [Fact]
  public void Constructor_DuplicatesAndDisorder_AreSortedAndRemoved()
  {
    RenderRequest request = new([3, 1, 3], [RenditionKind.Page, RenditionKind.Thumbnail, RenditionKind.Page]);

    Assert.Equal([1, 3], request.SourceIndexes);
    Assert.Equal([RenditionKind.Thumbnail, RenditionKind.Page], request.Kinds);
  }

  [Fact]
  public void Constructor_NoKinds_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new RenderRequest(null, []));
  }

  [Fact]
  public void Constructor_NullKinds_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new RenderRequest(null, null!)); // null! tests the guard.
  }

  [Theory]
  [InlineData(new int[] { })]
  [InlineData(new[] { -1 })]
  [InlineData(new[] { 2, -5 })]
  public void Constructor_EmptyOrNegativeIndexes_ThrowsArgumentException(int[] indexes)
  {
    Assert.Throws<ArgumentException>(() => new RenderRequest(indexes, [RenditionKind.Thumbnail]));
  }

  [Theory]
  [InlineData(0, new int[] { })]
  [InlineData(3, new[] { 0, 1, 2 })]
  public void PagesOf_EveryPage_IsEachPageOfTheFile(int pageCount, int[] expected)
  {
    Assert.Equal(expected, RenderRequest.AtUpload.PagesOf(pageCount));
  }

  [Fact]
  public void PagesOf_SomePages_SkipsThosePastTheEnd()
  {
    RenderRequest request = new([0, 2, 7], [RenditionKind.Preview]);

    Assert.Equal([0, 2], request.PagesOf(3));
  }

  [Fact]
  public void PagesOf_NegativeCount_ThrowsArgumentOutOfRange()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => RenderRequest.AtUpload.PagesOf(-1));
  }

  [Fact]
  public void Equals_SamePagesAndKinds_AreEqualWithTheSameHash()
  {
    RenderRequest a = new([2, 1], [RenditionKind.Preview, RenditionKind.Page]);
    RenderRequest b = new([1, 2], [RenditionKind.Page, RenditionKind.Preview]);

    Assert.Equal(a, b);
    Assert.Equal(a.GetHashCode(), b.GetHashCode());
  }

  [Fact]
  public void Equals_AllPagesAndSomePages_AreNotEqual()
  {
    Assert.NotEqual(new RenderRequest(null, [RenditionKind.Page]), new RenderRequest([0], [RenditionKind.Page]));
    Assert.NotEqual(new RenderRequest([0], [RenditionKind.Page]), new RenderRequest([0], [RenditionKind.Thumbnail]));
  }

  [Fact]
  public void RenderedPages_PagesInOrderInsideTheFile_AreKept()
  {
    PageRenditions first = new(0, ".jpg", null, null);
    PageRenditions third = new(2, ".jpg", null, null);

    using (RenderedPages rendered = new(3, [first, third]))
    {
      Assert.Equal(3, rendered.PageCount);
      Assert.Equal([first, third], rendered.Pages);
    }
  }

  [Theory]
  [InlineData(new[] { 3 })]
  [InlineData(new[] { -1 })]
  [InlineData(new[] { 1, 1 })]
  [InlineData(new[] { 2, 0 })]
  public void RenderedPages_PageOutsideRepeatedOrOutOfOrder_ThrowsArgumentException(int[] indexes)
  {
    List<PageRenditions> pages = indexes.Select(i => new PageRenditions(i, ".jpg", null, null)).ToList();

    Assert.Throws<ArgumentException>(() => new RenderedPages(3, pages));
  }

  [Fact]
  public void RenderedPages_Dispose_DisposesTheOwner()
  {
    Owner owner = new();

    new RenderedPages(0, [], owner).Dispose();

    Assert.True(owner.Disposed);
  }

  [Fact]
  public void PageRenditions_ContentTypeOf_IsPdfForThePageAndTheImageTypeOtherwise()
  {
    PageRenditions page = new(0, ".jpg", null, null);

    Assert.Equal(ContentTypes.Pdf, page.ContentTypeOf(RenditionKind.Page));
    Assert.Equal(ContentTypes.Jpeg, page.ContentTypeOf(RenditionKind.Thumbnail));
    Assert.Equal(ContentTypes.Jpeg, page.ContentTypeOf(RenditionKind.Preview));
  }

  [Fact]
  public void PageRenditions_OpenerFor_ReturnsEachKindsOpenerOrNull()
  {
    Func<CancellationToken, Task<Stream>> thumbnail = _ => Task.FromResult<Stream>(new MemoryStream());
    Func<CancellationToken, Task<Stream>> pdf = _ => Task.FromResult<Stream>(new MemoryStream());
    PageRenditions page = new(0, ".jpg", thumbnail, pdf);

    Assert.Same(thumbnail, page.OpenerFor(RenditionKind.Thumbnail));
    Assert.Same(pdf, page.OpenerFor(RenditionKind.Page));
    Assert.Null(page.OpenerFor(RenditionKind.Preview));
    Assert.Throws<ArgumentOutOfRangeException>(() => page.OpenerFor((RenditionKind)99));
  }

  private sealed class Owner : IDisposable
  {
    public bool Disposed { get; private set; }

    public void Dispose() => Disposed = true;
  }
}