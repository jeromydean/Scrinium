namespace Scrinium.Desktop.Tests;

/// <summary>
/// The third-party license and notice texts (third-party/) must be copied into the
/// program's output so they ship with its binaries.
/// </summary>
public sealed class ThirdPartyLicensesTests
{
  [Theory]
  [InlineData("README.md")]
  [InlineData("licenses/avalonia.txt")]
  [InlineData("licenses/angle.txt")]
  [InlineData("licenses/skiasharp-harfbuzzsharp-third-party-notices.txt")]
  [InlineData("licenses/communitytoolkit-mvvm.md")]
  [InlineData("licenses/pdfjs.txt")]
  [InlineData("licenses/material-icons.txt")]
  [InlineData("licenses/material-design-icons.txt")]
  [InlineData("licenses/dock.txt")]
  public void BuildOutput_ThirdPartyFolder_ContainsLicenseFile(string relativePath)
  {
    string path = Path.Combine(AppContext.BaseDirectory, "third-party", relativePath);

    Assert.True(File.Exists(path), $"Missing {path}");
    Assert.NotEqual(0, new FileInfo(path).Length);
  }
}