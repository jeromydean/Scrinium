using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public class UpcDigitsTests
{
  // One line per rule of the zero suppression: the maker's third digit 0 to 2, then 3, 4 and 5 to 9 as the last digit.
  [Theory]
  [InlineData("0042100005264", "04252614")]
  [InlineData("0012300000451", "01234531")]
  [InlineData("0012340000054", "01234544")]
  [InlineData("0012345000058", "01234558")]
  [InlineData("0112345000057", "11234557")]
  public void TryGetUpcE_NumberWithAShortForm_ReturnsTheEightPrintedDigits(string number, string expected)
  {
    Assert.True(UpcDigits.TryGetUpcE(number, out string? digits));
    Assert.Equal(expected, digits);
  }

  [Theory]
  [InlineData("0012345678905")]
  [InlineData("0212345000056")]
  [InlineData("2000000000015")]
  [InlineData("123")]
  [InlineData(null)]
  public void TryGetUpcE_NumberWithoutAShortForm_ReturnsFalse(string? number)
  {
    Assert.False(UpcDigits.TryGetUpcE(number, out string? digits));
    Assert.Null(digits);
  }

  [Theory]
  [InlineData("0042100005264", "042100005264")]
  [InlineData("2000000000015", null)]
  [InlineData("04210000526X4", null)]
  [InlineData("042100005264", null)]
  [InlineData(null, null)]
  public void TryGetUpcA_Number_ReturnsTheTwelveDigitsOfAUpc(string? number, string? expected)
  {
    Assert.Equal(expected is not null, UpcDigits.TryGetUpcA(number, out string? digits));
    Assert.Equal(expected, digits);
  }
}