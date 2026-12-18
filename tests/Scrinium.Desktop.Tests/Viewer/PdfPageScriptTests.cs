using System.Text.Json;
using Scrinium.Desktop.Viewer;

namespace Scrinium.Desktop.Tests.Viewer;

public class PdfPageScriptTests
{
  [Fact]
  public void ShowPage_Bytes_PassesThemAsOneBase64StringThatRoundTrips()
  {
    byte[] pdf = [0x25, 0x50, 0x44, 0x46, 0x00, 0xFF, 0x10];

    string script = PdfPageScript.ShowPage(pdf);

    string argument = Assert.Single(Arguments(script, "showPage"));
    Assert.Equal(pdf, Convert.FromBase64String(argument));
  }

  [Theory]
  [InlineData("Plain sentence.")]
  [InlineData("Quotes \" and ' and \\ backslash")]
  [InlineData("</script><script>alert(1)</script>")]
  [InlineData("Line\nbreak and \u2028 separator")]
  public void ShowMessage_AnyText_IsEncodedSoItCannotBreakOutAndRoundTrips(string text)
  {
    string script = PdfPageScript.ShowMessage(text);

    Assert.DoesNotContain("</", script, StringComparison.Ordinal);
    Assert.DoesNotContain('\n', script);
    Assert.DoesNotContain('\u2028', script);
    Assert.Equal(text, Assert.Single(Arguments(script, "showMessage")));
  }

  [Fact]
  public void LoadPdfJs_Sources_PassesBothInOrder()
  {
    string script = PdfPageScript.LoadPdfJs("export { a };", "export { WorkerMessageHandler };");

    Assert.Equal(["export { a };", "export { WorkerMessageHandler };"], Arguments(script, "loadPdfJs"));
  }

  [Fact]
  public void Clear_Always_CallsClearWithoutArguments()
  {
    Assert.Equal("scrinium.clear();", PdfPageScript.Clear());
  }

  [Fact]
  public void ShowPage_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => PdfPageScript.ShowPage(null!)); // null! tests the guard.
  }

  // Reads the call's arguments back: the text between "scrinium.<function>(" and ");" is a list of
  // JSON strings, so wrapping it in [] must parse as a JSON array of the original values.
  private static string[] Arguments(string script, string function)
  {
    string prefix = "scrinium." + function + "(";
    Assert.StartsWith(prefix, script, StringComparison.Ordinal);
    Assert.EndsWith(");", script, StringComparison.Ordinal);
    string list = script[prefix.Length..^2];
    return JsonSerializer.Deserialize<string[]>("[" + list + "]") ?? [];
  }
}