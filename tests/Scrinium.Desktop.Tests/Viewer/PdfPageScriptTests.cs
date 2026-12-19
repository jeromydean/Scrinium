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
    Assert.Equal("void scrinium.clear();", PdfPageScript.Clear());
  }

  [Fact]
  public void AssetLoaded_IdAndBytes_PassesTheIdAsANumberAndBase64ThatRoundTrips()
  {
    byte[] data = [0x00, 0x61, 0x73, 0x6D, 0xFF];

    string script = PdfPageScript.AssetLoaded(12, data);

    JsonElement[] arguments = JsonArguments(script, "assetLoaded");
    Assert.Equal(2, arguments.Length);
    Assert.Equal(12, arguments[0].GetInt32());
    Assert.Equal(data, Convert.FromBase64String(arguments[1].GetString() ?? string.Empty));
  }

  [Fact]
  public void AssetFailed_Id_CallsAssetFailedWithTheId()
  {
    Assert.Equal("void scrinium.assetFailed(7);", PdfPageScript.AssetFailed(7));
  }

  [Fact]
  public void AssetLoaded_NullData_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => PdfPageScript.AssetLoaded(1, null!)); // null! tests the guard.
  }

  [Fact]
  public void ShowPage_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => PdfPageScript.ShowPage(null!)); // null! tests the guard.
  }

  public static TheoryData<string> EveryScript() =>
  [
    PdfPageScript.LoadPdfJs("a", "b"),
    PdfPageScript.ShowPage([1, 2, 3]),
    PdfPageScript.ShowMessage("text"),
    PdfPageScript.Clear(),
    PdfPageScript.AssetLoaded(1, [1]),
    PdfPageScript.AssetFailed(1),
  ];

  // WebKitGTK's adapter throws "Unsupported result type" when a script evaluates to a Promise (the
  // async viewer functions return one), which crashed the viewer on Linux (UI-7).
  [Theory]
  [MemberData(nameof(EveryScript))]
  public void EveryScript_Always_EvaluatesToUndefined(string script)
  {
    Assert.StartsWith("void scrinium.", script, StringComparison.Ordinal);
    Assert.EndsWith(");", script, StringComparison.Ordinal);
  }

  // Reads the call's arguments back: the text between "void scrinium.<function>(" and ");" is a list of
  // JSON strings, so wrapping it in [] must parse as a JSON array of the original values.
  private static string[] Arguments(string script, string function)
  {
    string prefix = "void scrinium." + function + "(";
    Assert.StartsWith(prefix, script, StringComparison.Ordinal);
    Assert.EndsWith(");", script, StringComparison.Ordinal);
    string list = script[prefix.Length..^2];
    return JsonSerializer.Deserialize<string[]>("[" + list + "]") ?? [];
  }

  // Like Arguments, for calls whose arguments aren't all strings.
  private static JsonElement[] JsonArguments(string script, string function)
  {
    string prefix = "void scrinium." + function + "(";
    Assert.StartsWith(prefix, script, StringComparison.Ordinal);
    Assert.EndsWith(");", script, StringComparison.Ordinal);
    string list = script[prefix.Length..^2];
    return JsonSerializer.Deserialize<JsonElement[]>("[" + list + "]") ?? [];
  }
}