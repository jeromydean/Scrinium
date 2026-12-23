using System.Text.Json;

namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class ViewerDiagnosticsTests
{
  private const string Object = """
    {"loadId":"a1","text":"Page 1 holds the word findword\n","marks":2,"isOcr":true,"tinted":false,"rotation":90,"percent":125,"spans":4,"spansOnPage":4,"busy":true,"canvas":{"left":0},"fit":"width","overflowsWidth":true}
    """;

  [Fact]
  public void Parse_Object_ReadsEveryField()
  {
    ViewerDiagnostics? diagnostics = ViewerDiagnostics.Parse(Object);

    Assert.Equal(new ViewerDiagnostics("a1", "Page 1 holds the word findword\n", 2, true, false, 90, 125, 4, 4, true, "width", true), diagnostics);
  }

  [Fact]
  public void Parse_ObjectInsideAJsonString_ReadsIt()
  {
    string encoded = JsonSerializer.Serialize(Object);

    ViewerDiagnostics? diagnostics = ViewerDiagnostics.Parse(encoded);

    Assert.Equal("a1", diagnostics?.LoadId);
    Assert.Equal(90, diagnostics?.Rotation);
  }

  [Fact]
  public void Parse_MissingAndWrongTypedFields_ReadAsEmpty()
  {
    ViewerDiagnostics? diagnostics = ViewerDiagnostics.Parse("""{"text":null,"marks":"2","isOcr":"true","rotation":null,"fit":3,"overflowsWidth":"true"}""");

    Assert.Equal(new ViewerDiagnostics(null, null, 0, false, false, 0, 0, 0, 0, false, null, false), diagnostics);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("null")]
  [InlineData("[1]")]
  [InlineData("{not json")]
  public void Parse_NotAnObject_ReturnsNull(string? json)
  {
    Assert.Null(ViewerDiagnostics.Parse(json));
  }
}