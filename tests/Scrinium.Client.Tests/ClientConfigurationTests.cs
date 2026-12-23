using System.Text;
using Microsoft.Extensions.Configuration;

namespace Scrinium.Client.Tests;

public sealed class ClientConfigurationTests
{
  [Fact]
  public void Read_NoSection_ReturnsDefaults()
  {
    ClientSettings settings = ClientConfiguration.Read(FromJson("{}"));

    Assert.Equal(ClientSettings.Default, settings);
    Assert.Null(settings.UserGuideUrl);
  }

  [Fact]
  public void Read_EverySetting_ReturnsThemWithTheApiAddressEndingInASlash()
  {
    ClientSettings settings = ClientConfiguration.Read(FromJson("""
      {"Scrinium":{"ApiBaseUrl":"https://api.example","Authority":"https://id.example/realms/x","HidePlanned":true,"UserGuideUrl":"https://docs.example/guide"}}
      """));

    Assert.Equal(new Uri("https://api.example/"), settings.ApiBaseUrl);
    Assert.Equal("https://id.example/realms/x", settings.Authority.ToString());
    Assert.True(settings.HidePlanned);
    Assert.Equal(new Uri("https://docs.example/guide"), settings.UserGuideUrl);
  }

  [Fact]
  public void Read_BlankValues_FallBackToDefaults()
  {
    ClientSettings settings = ClientConfiguration.Read(FromJson("""{"Scrinium":{"ApiBaseUrl":" ","UserGuideUrl":""}}"""));

    Assert.Equal(ScriniumClientOptions.DefaultApiBaseUrl, settings.ApiBaseUrl);
    Assert.Null(settings.UserGuideUrl);
  }

  [Theory]
  [InlineData("""{"Scrinium":{"ApiBaseUrl":"ftp://api.example"}}""")]
  [InlineData("""{"Scrinium":{"Authority":"realms/x"}}""")]
  [InlineData("""{"Scrinium":{"UserGuideUrl":"docs/guide"}}""")]
  [InlineData("""{"Scrinium":{"HidePlanned":"maybe"}}""")]
  public void Read_BadValue_ThrowsArgumentException(string json)
  {
    Assert.Throws<ArgumentException>(() => ClientConfiguration.Read(FromJson(json)));
  }

  [Fact]
  public void Read_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => ClientConfiguration.Read(null!)); // null! tests the guard.
  }

  [Fact]
  public void AppSettingsFile_ShippedWithTheDesktopApp_ReadsAsTheDefaults()
  {
    string path = Path.Combine(RepoRoot(), "src", "Scrinium.Desktop", ClientConfiguration.FileName);
    IConfiguration configuration = new ConfigurationBuilder().AddJsonFile(path, optional: false).Build();

    ClientSettings settings = ClientConfiguration.Read(configuration);

    Assert.Equal(ClientSettings.Default with { UserGuideUrl = ScriniumClientOptions.DefaultUserGuideUrl }, settings);
  }

  private static IConfiguration FromJson(string json) =>
    new ConfigurationBuilder().AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json))).Build();

  private static string RepoRoot()
  {
    DirectoryInfo? directory = new(AppContext.BaseDirectory);
    while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Scrinium.slnx")))
    {
      directory = directory.Parent;
    }

    return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
  }
}