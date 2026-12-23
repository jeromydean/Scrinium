using Scrinium.Core.Search;

namespace Scrinium.Core.Tests;

public sealed class SearchIndexNamesTests
{
  [Fact]
  public void Concrete_AnyTime_IsTheAliasDashTheUtcTimeToTheSecond()
  {
    DateTimeOffset at = new(2026, 12, 23, 11, 5, 9, TimeSpan.FromHours(2));

    Assert.Equal("scrinium-20261223090509", SearchIndexNames.Concrete("scrinium", at));
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public void Concrete_BlankAlias_ThrowsArgumentException(string alias)
  {
    Assert.Throws<ArgumentException>(() => SearchIndexNames.Concrete(alias, DateTimeOffset.UnixEpoch));
  }

  [Theory]
  [InlineData("scrinium-20261223090509", true)]
  [InlineData("scrinium", false)]
  [InlineData("scrinium-2026", false)]
  [InlineData("scrinium-2026122309050x", false)]
  [InlineData("other-20261223090509", false)]
  [InlineData(null, false)]
  public void IsConcreteOf_Name_TellsWhetherItIsAConcreteIndexOfTheAlias(string? index, bool expected)
  {
    Assert.Equal(expected, SearchIndexNames.IsConcreteOf("scrinium", index));
  }
}