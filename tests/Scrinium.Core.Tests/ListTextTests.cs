using Scrinium.Core.Metadata;

namespace Scrinium.Core.Tests;

public sealed class ListTextTests
{
  [Theory]
  [InlineData(null, null)]
  [InlineData("", null)]
  [InlineData("   ", null)]
  [InlineData("  Finance ", "Finance")]
  public void Normalize_Value_TrimsOrReturnsNull(string? value, string? expected)
  {
    Assert.Equal(expected, ListText.Normalize(value));
  }

  [Fact]
  public void KeyOf_Name_IsTrimmedAndUpperInvariant()
  {
    Assert.Equal("FINANCE Q1", ListText.KeyOf(" Finance q1 "));
  }

  [Theory]
  [InlineData("Finance")]
  [InlineData("  Finance  ")]
  [InlineData("12345")]
  public void ValidateName_Normal_ReturnsNull(string name)
  {
    Assert.Null(ListText.ValidateName(name, 10));
  }

  [Theory]
  [InlineData(null, "The name can't be empty.")]
  [InlineData("   ", "The name can't be empty.")]
  [InlineData("12345678901", "The name can be at most 10 characters.")]
  [InlineData("Line\nbreak", "The name can't contain control characters such as line breaks or tabs.")]
  [InlineData("Tab\there", "The name can't contain control characters such as line breaks or tabs.")]
  public void ValidateName_Invalid_ReturnsTheMessage(string? name, string expected)
  {
    Assert.Equal(expected, ListText.ValidateName(name, 10));
  }

  [Fact]
  public void ValidateName_ExactlyMaxAfterTrimming_ReturnsNull()
  {
    Assert.Null(ListText.ValidateName("  1234567890  ", 10));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("  ")]
  public void ValidateDescription_Blank_ReturnsNull(string? description)
  {
    Assert.Null(ListText.ValidateDescription(description, 10));
  }

  [Theory]
  [InlineData("12345678901", "The description can be at most 10 characters.")]
  [InlineData("a\u0007b", "The description can't contain control characters such as line breaks or tabs.")]
  public void ValidateDescription_Invalid_ReturnsTheMessage(string description, string expected)
  {
    Assert.Equal(expected, ListText.ValidateDescription(description, 10));
  }
}