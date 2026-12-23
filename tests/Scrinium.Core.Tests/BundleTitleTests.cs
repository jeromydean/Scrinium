using Scrinium.Core.Models;

namespace Scrinium.Core.Tests;

public sealed class BundleTitleTests
{
  [Theory]
  [InlineData(" Lease agreement ", "Invoice.pdf", "Lease agreement")]
  [InlineData(null, "Invoice.pdf", "Document 10423 · Invoice.pdf")]
  [InlineData("  ", "Invoice.pdf", "Document 10423 · Invoice.pdf")]
  [InlineData(null, null, "Document 10423")]
  [InlineData(null, "", "Document 10423")]
  public void Display_TitleAndFileName_UsesTheTitleElseNumberAndFileName(string? fileTitle, string? fileName, string expected)
  {
    Assert.Equal(expected, BundleTitle.Display(fileTitle, 10423, fileName));
  }
}