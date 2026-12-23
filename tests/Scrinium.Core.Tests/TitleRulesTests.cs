using Scrinium.Core.Metadata;

namespace Scrinium.Core.Tests;

public sealed class TitleRulesTests
{
  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  [InlineData("Signed lease")]
  [InlineData("  Signed lease  ")]
  public void Validate_BlankOrNormal_ReturnsNull(string? title)
  {
    Assert.Null(TitleRules.Validate(title));
  }

  [Fact]
  public void Validate_TwoHundredCharacters_ReturnsNullAndMoreReturnsTheMessage()
  {
    Assert.Null(TitleRules.Validate(new string('a', 200)));
    Assert.Equal("The title can be at most 200 characters.", TitleRules.Validate(new string('a', 201)));
  }

  [Fact]
  public void Validate_ControlCharacter_ReturnsTheMessage()
  {
    Assert.Equal("The title can't contain control characters such as line breaks or tabs.", TitleRules.Validate("Signed\nlease"));
  }
}