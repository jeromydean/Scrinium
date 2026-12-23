using Scrinium.Core.Models;

namespace Scrinium.Core.Tests;

public sealed class BundleTitleTests
{
  [Theory]
  [InlineData(null, " Lease agreement ", "Invoice.pdf", "Lease agreement")]
  [InlineData(null, null, "Invoice.pdf", "Document 10423 · Invoice.pdf")]
  [InlineData(null, "  ", "Invoice.pdf", "Document 10423 · Invoice.pdf")]
  [InlineData(null, null, null, "Document 10423")]
  [InlineData(null, null, "", "Document 10423")]
  public void Display_NoStoredTitle_UsesTheFileTitleElseNumberAndFileName(string? title, string? fileTitle, string? fileName, string expected)
  {
    Assert.Equal(expected, BundleTitle.Display(title, fileTitle, 10423, fileName));
  }

  [Theory]
  [InlineData(" Signed lease ", "Lease agreement", "Invoice.pdf", "Signed lease")]
  [InlineData("Signed lease", null, null, "Signed lease")]
  public void Display_StoredTitle_ComesFirst(string title, string? fileTitle, string? fileName, string expected)
  {
    Assert.Equal(expected, BundleTitle.Display(title, fileTitle, 10423, fileName));
  }

  [Theory]
  [InlineData("")]
  [InlineData("   ")]
  public void Display_BlankStoredTitle_IsIgnored(string title)
  {
    Assert.Equal("Lease agreement", BundleTitle.Display(title, "Lease agreement", 10423, "Invoice.pdf"));
  }
}