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
  [InlineData(null, "Lease agreement", 10423L, "Lease.pdf", "Lease agreement")]
  [InlineData(null, "  Lease agreement ", 10423L, "Lease.pdf", "Lease agreement")]
  [InlineData(null, " ", 10423L, "Lease.pdf", "Document 10423 · Lease.pdf")]
  [InlineData(null, null, 10423L, "Lease.pdf", "Document 10423 · Lease.pdf")]
  [InlineData(null, null, 10423L, null, "Document 10423")]
  [InlineData(null, null, null, "Lease.pdf", "Document ? · Lease.pdf")]
  [InlineData(" Signed lease ", "Lease agreement", 10423L, "Lease.pdf", "Signed lease")]
  [InlineData("Signed lease", null, 10423L, null, "Signed lease")]
  [InlineData("  ", "Lease agreement", 10423L, "Lease.pdf", "Lease agreement")]
  public void ForResult_Parts_UsesTheStoredTitleThenTheFileTitleElseNumberAndFileName(string? title, string? fileTitle, long? number, string? fileName, string expected)
  {
    Assert.Equal(expected, DocumentTitle.ForResult(title, fileTitle, number, fileName));
  }

  [Theory]
  [InlineData(null, "Lease agreement", "Lease.pdf", "10423 · Lease agreement")]
  [InlineData(null, " Lease agreement ", "Lease.pdf", "10423 · Lease agreement")]
  [InlineData(null, null, "Invoice.pdf", "10423 · Invoice.pdf")]
  [InlineData(null, " ", "Invoice.pdf", "10423 · Invoice.pdf")]
  [InlineData(null, null, null, "Document 10423")]
  [InlineData("Signed lease", "Lease agreement", "Lease.pdf", "10423 · Signed lease")]
  [InlineData(" ", "Lease agreement", "Lease.pdf", "10423 · Lease agreement")]
  public void ForTab_Parts_PutsTheNumberBeforeTheStoredTitleThenTheFileTitleElseTheFileName(string? title, string? fileTitle, string? fileName, string expected)
  {
    Assert.Equal(expected, DocumentTitle.ForTab(10423, title, fileTitle, fileName));
  }

  [Theory]
  [InlineData("Signed lease", null, true)]
  [InlineData(null, "Lease agreement", true)]
  [InlineData(" ", " ", false)]
  [InlineData(null, null, false)]
  public void HasTitle_Parts_IsTrueWhenEitherTitleIsSet(string? title, string? fileTitle, bool expected)
  {
    Assert.Equal(expected, DocumentTitle.HasTitle(title, fileTitle));
  }
}