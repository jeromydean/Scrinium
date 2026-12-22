using System.Text.Json;
using Scrinium.Client.Viewing;
using Scrinium.Desktop.Viewer;

namespace Scrinium.Desktop.Tests.Viewer;

public class PdfPageScriptTests
{
  [Fact]
  public void ShowPage_Bytes_PassesThemAsOneBase64StringThatRoundTrips()
  {
    byte[] pdf = [0x25, 0x50, 0x44, 0x46, 0x00, 0xFF, 0x10];

    string script = PdfPageScript.ShowPage(pdf);

    JsonElement argument = JsonArguments(script, "showPage")[0];
    Assert.Equal(pdf, Convert.FromBase64String(argument.GetString() ?? string.Empty));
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

  [Fact]
  public void ShowPage_BytesAndView_PassesTheBytesAndTheViewAsAnObject()
  {
    byte[] pdf = [1, 2, 3];
    PageViewState view = new(ZoomFit.None, 125, 90, ["harbor street", "lease"], true);

    JsonElement[] arguments = JsonArguments(PdfPageScript.ShowPage(pdf, view, 7), "showPage");

    Assert.Equal(2, arguments.Length);
    Assert.Equal(pdf, Convert.FromBase64String(arguments[0].GetString() ?? string.Empty));
    AssertView(arguments[1], "none", 125, 90, ["harbor street", "lease"], true, 7);
  }

  [Theory]
  [InlineData(ZoomFit.Width, "width")]
  [InlineData(ZoomFit.Page, "page")]
  [InlineData(ZoomFit.None, "none")]
  public void SetView_Fit_IsSentByName(ZoomFit fit, string expected)
  {
    JsonElement argument = Assert.Single(JsonArguments(PdfPageScript.SetView(PageViewState.Default with { Fit = fit }, 3), "setView"));

    Assert.Equal(expected, argument.GetProperty("fit").GetString());
    Assert.Equal(3, argument.GetProperty("seq").GetInt32());
  }

  [Fact]
  public void ShowPage_BytesOnly_SendsTheDefaultView()
  {
    JsonElement[] arguments = JsonArguments(PdfPageScript.ShowPage([1]), "showPage");

    AssertView(arguments[1], "width", 100, 0, [], false, 0);
  }

  [Theory]
  [InlineData("</script><script>alert(1)</script>")]
  [InlineData("quote \" and \\ backslash")]
  [InlineData("line\nbreak \u2028")]
  public void SetView_MarkWithAnyText_IsEncodedSoItCannotBreakOutAndRoundTrips(string mark)
  {
    string script = PdfPageScript.SetView(PageViewState.Default with { Marks = [mark] }, 1);

    Assert.DoesNotContain("</script>", script, StringComparison.OrdinalIgnoreCase);
    JsonElement argument = Assert.Single(JsonArguments(script, "setView"));
    Assert.Equal(mark, argument.GetProperty("marks")[0].GetString());
  }

  [Fact]
  public void SetView_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => PdfPageScript.SetView(null!, 1)); // null! tests the guard.
  }

  [Fact]
  public void ShowPage_NullView_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => PdfPageScript.ShowPage([1], null!, 1)); // null! tests the guard.
  }

  [Fact]
  public void ReadDiagnostics_Always_EvaluatesToTheViewersDiagnosticsAsJson()
  {
    Assert.Equal("JSON.stringify(window.scrinium.diagnostics())", PdfPageScript.ReadDiagnostics());
  }

  private static void AssertView(JsonElement view, string fit, int percent, int rotation, string[] marks, bool showOcrText, int seq)
  {
    Assert.Equal(fit, view.GetProperty("fit").GetString());
    Assert.Equal(percent, view.GetProperty("percent").GetInt32());
    Assert.Equal(rotation, view.GetProperty("rotation").GetInt32());
    Assert.Equal(marks, view.GetProperty("marks").EnumerateArray().Select(m => m.GetString()));
    Assert.Equal(showOcrText, view.GetProperty("showOcrText").GetBoolean());
    Assert.Equal(seq, view.GetProperty("seq").GetInt32());
  }

  public static TheoryData<string> EveryScript() =>
  [
    PdfPageScript.LoadPdfJs("a", "b"),
    PdfPageScript.ShowPage([1, 2, 3]),
    PdfPageScript.ShowPage([1, 2, 3], PageViewState.Default, 2),
    PdfPageScript.SetView(PageViewState.Default, 2),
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