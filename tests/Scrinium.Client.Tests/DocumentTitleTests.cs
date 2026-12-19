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
}