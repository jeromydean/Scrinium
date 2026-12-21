namespace Scrinium.Processing.Tests;

/// <summary>
/// The third-party license and notice texts (third-party/) must be copied into the processing worker's
/// output so they ship with its binaries, including the renderer's (ING-1).
/// </summary>
public sealed class ThirdPartyLicensesTests
{
  [Theory]
  [InlineData("README.md")]
  [InlineData("licenses/dotnet.txt")]
  [InlineData("licenses/npgsql.txt")]
  [InlineData("licenses/pdftoimage.txt")]
  [InlineData("licenses/pdfium.txt")]
  [InlineData("licenses/pdfsharp.txt")]
  [InlineData("licenses/libtiff-net.txt")]
  [InlineData("licenses/skiasharp-harfbuzzsharp.txt")]
  public void BuildOutput_ThirdPartyFolder_ContainsLicenseFile(string relativePath)
  {
    string path = Path.Combine(AppContext.BaseDirectory, "third-party", relativePath);

    Assert.True(File.Exists(path), $"Missing {path}");
    Assert.NotEqual(0, new FileInfo(path).Length);
  }
}