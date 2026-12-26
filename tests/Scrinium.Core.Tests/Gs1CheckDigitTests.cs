using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public class Gs1CheckDigitTests
{
  [Theory]
  [InlineData("10012345678902", true)]
  [InlineData("10012345678903", false)]
  [InlineData("20000004", true)]
  [InlineData("1001234567890X", false)]
  [InlineData("0", false)]
  [InlineData("", false)]
  [InlineData(null, false)]
  public void IsValid_Digits_ChecksTheLastOne(string? digits, bool expected)
  {
    Assert.Equal(expected, Gs1CheckDigit.IsValid(digits));
  }

  [Theory]
  [InlineData("200000000001", '5')]
  [InlineData("0", '0')]
  public void For_Digits_ReturnsTheCheckDigit(string digits, char expected)
  {
    Assert.Equal(expected, Gs1CheckDigit.For(digits));
  }

  [Theory]
  [InlineData("")]
  [InlineData("12a")]
  public void For_NotDigits_ThrowsArgumentException(string digits)
  {
    Assert.Throws<ArgumentException>(() => Gs1CheckDigit.For(digits));
  }
}