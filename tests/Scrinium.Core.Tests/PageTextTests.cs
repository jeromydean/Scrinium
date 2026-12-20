using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class PageTextTests
{
  [Fact]
  public void Create_ValidInputs_SetsPageAndText()
  {
    Identity sourceFileId = Identity.FromGuid(Guid.NewGuid());

    PageText pageText = PageText.Create(sourceFileId, 3, "Invoice total 42");

    Assert.Equal(sourceFileId, pageText.SourceFileId);
    Assert.Equal(3, pageText.SourceIndex);
    Assert.Equal("Invoice total 42", pageText.Text);
  }

  [Fact]
  public void Create_EmptyTextOnFirstPage_IsAllowed()
  {
    PageText pageText = PageText.Create(Identity.FromGuid(Guid.NewGuid()), 0, string.Empty);

    Assert.Equal(0, pageText.SourceIndex);
    Assert.Equal(string.Empty, pageText.Text);
  }

  [Fact]
  public void Create_NullSourceFileId_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => PageText.Create(null!, 0, "text")); // null! tests the guard.
  }

  [Fact]
  public void Create_NullText_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => PageText.Create(Identity.FromGuid(Guid.NewGuid()), 0, null!)); // null! tests the guard.
  }

  [Fact]
  public void Create_NegativeSourceIndex_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => PageText.Create(Identity.FromGuid(Guid.NewGuid()), -1, "text"));
  }
}