using Scrinium.Client.Preferences;

namespace Scrinium.Client.Tests;

public sealed class ThemeToggleTests
{
  [Theory]
  [InlineData(true, ThemePreference.Light)]
  [InlineData(false, ThemePreference.Dark)]
  public void Next_ShownTheme_GivesTheOther(bool shownDark, ThemePreference expected)
  {
    Assert.Equal(expected, ThemeToggle.Next(shownDark));
  }
}