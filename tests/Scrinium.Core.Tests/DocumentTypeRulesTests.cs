using Scrinium.Core.Metadata;

namespace Scrinium.Core.Tests;

public sealed class DocumentTypeRulesTests
{
  [Fact]
  public void ValidateName_EightyCharacters_ReturnsNullAndEightyOneReturnsTheMessage()
  {
    Assert.Null(DocumentTypeRules.ValidateName(new string('a', 80)));
    Assert.Equal("The name can be at most 80 characters.", DocumentTypeRules.ValidateName(new string('a', 81)));
  }

  [Theory]
  [InlineData(null)]
  [InlineData(" ")]
  public void ValidateName_Blank_ReturnsTheMessage(string? name)
  {
    Assert.Equal("The name can't be empty.", DocumentTypeRules.ValidateName(name));
  }

  [Fact]
  public void ValidateDescription_TooLong_ReturnsTheMessage()
  {
    Assert.Equal("The description can be at most 200 characters.", DocumentTypeRules.ValidateDescription(new string('a', 201)));
  }
}