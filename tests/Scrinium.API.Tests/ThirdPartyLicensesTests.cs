namespace Scrinium.API.Tests;

/// <summary>
/// The third-party license and notice texts (third-party/) must be copied into the
/// program's output so they ship with its binaries.
/// </summary>
public sealed class ThirdPartyLicensesTests
{
  [Theory]
  [InlineData("README.md")]
  [InlineData("licenses/dotnet.txt")]
  [InlineData("licenses/aspnetcore-third-party-notices.txt")]
  [InlineData("licenses/npgsql.txt")]
  [InlineData("licenses/swashbuckle.txt")]
  [InlineData("licenses/newtonsoft-json.md")]
  public void BuildOutput_ThirdPartyFolder_ContainsLicenseFile(string relativePath)
  {
    string path = Path.Combine(AppContext.BaseDirectory, "third-party", relativePath);

    Assert.True(File.Exists(path), $"Missing {path}");
    Assert.NotEqual(0, new FileInfo(path).Length);
  }
}