using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class PageTextTests
{
  [Fact]
  public void Create_ValidInputs_SetsPageAndText()
  {
    Identity sourceFileId = Identity.FromGuid(Guid.NewGuid());

    PageText pageText = PageText.Create(sourceFileId, 3, "Invoice total 42", PageTextSource.TextLayer);

    Assert.Equal(sourceFileId, pageText.SourceFileId);
    Assert.Equal(3, pageText.SourceIndex);
    Assert.Equal("Invoice total 42", pageText.Text);
    Assert.Equal(PageTextSource.TextLayer, pageText.Source);
  }

  [Fact]
  public void Create_OcrSource_KeepsTheSource()
  {
    PageText pageText = PageText.Create(Identity.FromGuid(Guid.NewGuid()), 0, "Scanned", PageTextSource.Ocr);

    Assert.Equal(PageTextSource.Ocr, pageText.Source);
  }

  [Fact]
  public void Create_UnknownSource_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => PageText.Create(Identity.FromGuid(Guid.NewGuid()), 0, "text", (PageTextSource)99));
  }

  [Fact]
  public void Create_EmptyTextOnFirstPage_IsAllowed()
  {
    PageText pageText = PageText.Create(Identity.FromGuid(Guid.NewGuid()), 0, string.Empty, PageTextSource.TextLayer);

    Assert.Equal(0, pageText.SourceIndex);
    Assert.Equal(string.Empty, pageText.Text);
  }

  [Fact]
  public void Create_NullSourceFileId_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => PageText.Create(null!, 0, "text", PageTextSource.TextLayer)); // null! tests the guard.
  }

  [Fact]
  public void Create_NullText_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => PageText.Create(Identity.FromGuid(Guid.NewGuid()), 0, null!, PageTextSource.TextLayer)); // null! tests the guard.
  }

  [Fact]
  public void Create_NegativeSourceIndex_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => PageText.Create(Identity.FromGuid(Guid.NewGuid()), -1, "text", PageTextSource.TextLayer));
  }
}