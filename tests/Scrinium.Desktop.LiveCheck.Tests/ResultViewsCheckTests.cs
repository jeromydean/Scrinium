using Scrinium.Desktop.LiveCheck.Checks;

namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class ResultViewsCheckTests
{
  [Theory]
  [InlineData("Éclair", "eclair")]
  [InlineData("Banana", "banana")]
  [InlineData("ÅNGSTRÖM café", "angstrom cafe")]
  [InlineData("", "")]
  public void FoldForSort_Text_RemovesAccentsAndCase(string text, string expected)
  {
    Assert.Equal(expected, ResultViewsCheck.FoldForSort(text));
  }

  [Fact]
  public void IsSorted_TitleWordsAToZ_IsTrueOnlyWhenFolded()
  {
    List<string> titles = ResultViewsCheck.TitleWords.Select(w => w + " rv1.pdf").ToList();

    Assert.True(ResultViewsCheck.IsSorted(titles, descending: false));
    Assert.False(ResultViewsCheck.IsSorted(titles, descending: true));

    // The words were chosen so that an ordinal sort orders them differently.
    Assert.NotEqual(titles, titles.Order(StringComparer.Ordinal));
  }

  [Fact]
  public void IsSorted_Reversed_IsTrueForDescending()
  {
    List<string> titles = ResultViewsCheck.TitleWords.Reverse().ToList();

    Assert.True(ResultViewsCheck.IsSorted(titles, descending: true));
    Assert.False(ResultViewsCheck.IsSorted(titles, descending: false));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(1)]
  public void IsSorted_NoneOrOne_IsTrue(int count)
  {
    List<string> titles = ResultViewsCheck.TitleWords.Take(count).ToList();

    Assert.True(ResultViewsCheck.IsSorted(titles, descending: false));
    Assert.True(ResultViewsCheck.IsSorted(titles, descending: true));
  }

  [Fact]
  public void StartsInOrder_MatchingAndMismatching_ComparesEachTitleWithItsWord()
  {
    List<string> titles = ResultViewsCheck.TitleWords.Select(w => w + " rv1a.pdf").ToList();

    Assert.True(ResultViewsCheck.StartsInOrder(titles, ResultViewsCheck.TitleWords));
    Assert.False(ResultViewsCheck.StartsInOrder([.. titles.AsEnumerable().Reverse()], ResultViewsCheck.TitleWords));
    Assert.False(ResultViewsCheck.StartsInOrder(titles.Take(3).ToList(), ResultViewsCheck.TitleWords));
  }
}