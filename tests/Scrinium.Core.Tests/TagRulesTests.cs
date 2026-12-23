using Scrinium.Core.Metadata;
using Scrinium.Core.Models;

namespace Scrinium.Core.Tests;

public sealed class TagRulesTests
{
  [Fact]
  public void ValidateName_FiftyCharacters_ReturnsNullAndFiftyOneReturnsTheMessage()
  {
    Assert.Null(TagRules.ValidateName(new string('a', 50)));
    Assert.Equal("The name can be at most 50 characters.", TagRules.ValidateName(new string('a', 51)));
  }

  [Fact]
  public void ValidateDescription_TwoHundredCharacters_ReturnsNullAndMoreReturnsTheMessage()
  {
    Assert.Null(TagRules.ValidateDescription(new string('a', 200)));
    Assert.Equal("The description can be at most 200 characters.", TagRules.ValidateDescription(new string('a', 201)));
  }

  [Theory]
  [InlineData("teal", TagColor.Teal)]
  [InlineData(" Teal ", TagColor.Teal)]
  [InlineData("SLATE", TagColor.Slate)]
  public void TryParseColor_PaletteName_ReturnsTheColour(string value, TagColor expected)
  {
    Assert.True(TagRules.TryParseColor(value, out TagColor color));
    Assert.Equal(expected, color);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("magenta")]
  [InlineData("3")]
  [InlineData("-1")]
  [InlineData("Blue, Red")]
  public void TryParseColor_NotAPaletteName_ReturnsFalse(string? value)
  {
    Assert.False(TagRules.TryParseColor(value, out _));
  }

  [Fact]
  public void ColorName_EveryColour_IsLowerCaseAndParsesBack()
  {
    Assert.Equal(12, Enum.GetValues<TagColor>().Length);
    Assert.All(Enum.GetValues<TagColor>(), c =>
    {
      string name = TagRules.ColorName(c);
      Assert.Equal(name.ToLowerInvariant(), name);
      Assert.True(TagRules.TryParseColor(name, out TagColor back));
      Assert.Equal(c, back);
    });
  }

  [Fact]
  public void BadColorMessage_Always_ListsThePalette()
  {
    Assert.Equal("The colour must be one of blue, indigo, purple, pink, red, orange, amber, lime, green, teal, cyan, slate.", TagRules.BadColorMessage);
  }
}