using Scrinium.Client.Metadata;

namespace Scrinium.Client.Tests.Metadata;

public sealed class TagPaletteTests
{
  private static readonly string[] ApiColorNames = ["blue", "indigo", "purple", "pink", "red", "orange", "amber", "lime", "green", "teal", "cyan", "slate"];

  [Fact]
  public void All_Palette_HasTheTwelveApiColoursInOrder()
  {
    Assert.Equal(ApiColorNames, TagPalette.All.Select(s => s.Name));
  }

  [Fact]
  public void All_EverySwatch_TextMeetsAaContrastOnItsChipInBothThemes()
  {
    Assert.All(TagPalette.All, s =>
    {
      Assert.True(TagPalette.ContrastRatio(s.LightChip, s.LightText) >= 4.5, s.Name + " light");
      Assert.True(TagPalette.ContrastRatio(s.DarkChip, s.DarkText) >= 4.5, s.Name + " dark");
    });
  }

  [Theory]
  [InlineData("#000000", "#FFFFFF", 21.0)]
  [InlineData("#FFFFFF", "#FFFFFF", 1.0)]
  [InlineData("#777777", "#FFFFFF", 4.48)]
  public void ContrastRatio_KnownPairs_MatchesWcag(string first, string second, double expected)
  {
    Assert.Equal(expected, TagPalette.ContrastRatio(first, second), 2);
  }

  [Theory]
  [InlineData("")]
  [InlineData("#FFF")]
  [InlineData("FFFFFFF")]
  [InlineData("#GGGGGG")]
  public void ContrastRatio_NotRrggbb_ThrowsFormatException(string color)
  {
    Assert.Throws<FormatException>(() => TagPalette.ContrastRatio(color, "#FFFFFF"));
  }

  [Theory]
  [InlineData("teal", "teal")]
  [InlineData("TEAL", "teal")]
  [InlineData("magenta", "slate")]
  [InlineData(null, "slate")]
  public void Find_Name_ReturnsItsSwatchOrTheFallback(string? name, string expected)
  {
    Assert.Equal(expected, TagPalette.Find(name).Name);
  }
}