using Scrinium.Core.Search;

namespace Scrinium.Core.Tests;

public class SortTitleTests
{
  [Theory]
  [InlineData("Lease", "File title", "a.pdf", "Lease")]
  [InlineData("  Lease  ", "File title", "a.pdf", "Lease")]
  [InlineData(null, "File title", "a.pdf", "File title")]
  [InlineData("  ", " File title ", "a.pdf", "File title")]
  [InlineData(null, null, "a.pdf", "a.pdf")]
  [InlineData("", " ", " a.pdf ", "a.pdf")]
  public void For_Precedence_TitleThenFileTitleThenFileName(string? title, string? fileTitle, string? fileName, string expected)
  {
    Assert.Equal(expected, SortTitle.For(title, fileTitle, fileName));
  }

  [Theory]
  [InlineData(null, null, null)]
  [InlineData(" ", "", "\t")]
  public void For_AllBlank_ReturnsNull(string? title, string? fileTitle, string? fileName)
  {
    Assert.Null(SortTitle.For(title, fileTitle, fileName));
  }

  [Fact]
  public void For_LongTitle_IsCutToTheMaximum()
  {
    string? value = SortTitle.For(new string('a', 300), null, "a.pdf");

    Assert.Equal(new string('a', SortTitle.MaxLength), value);
  }

  [Fact]
  public void Key_SurrogatePairAtTheCut_KeepsThePairWhole()
  {
    string text = new string('a', SortTitle.MaxLength - 1) + "\U0001F600" + "tail";

    string? value = SortTitle.Key(text);

    Assert.Equal(new string('a', SortTitle.MaxLength - 1), value);
  }

  [Theory]
  [InlineData(null, null)]
  [InlineData("  ", null)]
  [InlineData(" Jane Doe ", "Jane Doe")]
  public void Key_Value_IsTrimmedOrNull(string? value, string? expected)
  {
    Assert.Equal(expected, SortTitle.Key(value));
  }
}