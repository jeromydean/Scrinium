namespace Scrinium.Client.Tests;

public class DocumentTitleTests
{
  [Theory]
  [InlineData(1L, "Document 1")]
  [InlineData(10423L, "Document 10423")]
  [InlineData(1234567L, "Document 1234567")]
  public void For_Number_ReadsDocumentAndTheNumberWithoutGrouping(long number, string expected)
  {
    Assert.Equal(expected, DocumentTitle.For(number));
  }

  [Fact]
  public void For_Null_ReadsDocumentQuestionMark()
  {
    Assert.Equal("Document ?", DocumentTitle.For(null));
  }

  [Theory]
  [InlineData("Lease agreement", 10423L, "Lease.pdf", "Lease agreement")]
  [InlineData("  Lease agreement ", 10423L, "Lease.pdf", "Lease agreement")]
  [InlineData(" ", 10423L, "Lease.pdf", "Document 10423 · Lease.pdf")]
  [InlineData(null, 10423L, "Lease.pdf", "Document 10423 · Lease.pdf")]
  [InlineData(null, 10423L, null, "Document 10423")]
  [InlineData(null, null, "Lease.pdf", "Document ? · Lease.pdf")]
  public void ForResult_Parts_UsesTheFileTitleElseNumberAndFileName(string? fileTitle, long? number, string? fileName, string expected)
  {
    Assert.Equal(expected, DocumentTitle.ForResult(fileTitle, number, fileName));
  }

  [Theory]
  [InlineData("Lease agreement", "Lease.pdf", "10423 · Lease agreement")]
  [InlineData(" Lease agreement ", "Lease.pdf", "10423 · Lease agreement")]
  [InlineData(null, "Invoice.pdf", "10423 · Invoice.pdf")]
  [InlineData(" ", "Invoice.pdf", "10423 · Invoice.pdf")]
  [InlineData(null, null, "Document 10423")]
  public void ForTab_Parts_PutsTheNumberBeforeTheFileTitleElseTheFileName(string? fileTitle, string? fileName, string expected)
  {
    Assert.Equal(expected, DocumentTitle.ForTab(10423, fileTitle, fileName));
  }
}