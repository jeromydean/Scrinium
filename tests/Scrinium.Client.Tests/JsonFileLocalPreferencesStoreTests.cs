using Microsoft.Extensions.Logging.Abstractions;
using Scrinium.Client.Preferences;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class JsonFileLocalPreferencesStoreTests : IDisposable
{
  private readonly string _folder = Path.Combine(Path.GetTempPath(), "scrinium-prefs-" + Guid.NewGuid().ToString("N"));

  private string FilePath => Path.Combine(_folder, "nested", "desktop-preferences.json");

  public void Dispose()
  {
    if (Directory.Exists(_folder))
    {
      Directory.Delete(_folder, recursive: true);
    }
  }

  [Theory]
  [InlineData(ResultView.List)]
  [InlineData(ResultView.Table)]
  [InlineData(ResultView.Grid)]
  public async Task SaveAsyncThenLoad_View_RoundTrips(ResultView view)
  {
    await Store().SaveAsync(new LocalPreferences(view), TestContext.Current.CancellationToken);

    Assert.Equal(new LocalPreferences(view), Store().Load());
  }

  [Fact]
  public async Task SaveAsync_View_WritesItAsAString()
  {
    await Store().SaveAsync(new LocalPreferences(ResultView.Grid), TestContext.Current.CancellationToken);

    Assert.Contains("\"Grid\"", await File.ReadAllTextAsync(FilePath, TestContext.Current.CancellationToken), StringComparison.Ordinal);
  }

  [Fact]
  public async Task SaveAsync_Twice_LeavesNoTemporaryFileBehind()
  {
    await Store().SaveAsync(new LocalPreferences(ResultView.Table), TestContext.Current.CancellationToken);
    await Store().SaveAsync(new LocalPreferences(ResultView.Grid), TestContext.Current.CancellationToken);

    Assert.Equal([FilePath], Directory.GetFiles(Path.GetDirectoryName(FilePath)!)); // The folder exists: the file was just written.
    Assert.Equal(ResultView.Grid, Store().Load().View);
  }

  [Fact]
  public void Load_MissingFile_ReturnsTheDefaults()
  {
    Assert.Same(LocalPreferences.Default, Store().Load());
  }

  [Theory]
  [InlineData("")]
  [InlineData("   ")]
  [InlineData("{ not json")]
  [InlineData("null")]
  [InlineData("[1, 2]")]
  [InlineData("""{"view":"Mosaic"}""")]
  [InlineData("""{"view":7}""")]
  public async Task Load_EmptyInvalidOrUnknownValue_ReturnsTheDefaults(string content)
  {
    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!); // FilePath always has a folder.
    await File.WriteAllTextAsync(FilePath, content, TestContext.Current.CancellationToken);

    Assert.Equal(LocalPreferences.Default, Store().Load());
  }

  [Fact]
  public async Task SaveAsync_FolderIsAFile_IsIgnored()
  {
    Directory.CreateDirectory(_folder);
    await File.WriteAllTextAsync(Path.Combine(_folder, "nested"), "blocks the folder", TestContext.Current.CancellationToken);

    await Store().SaveAsync(new LocalPreferences(ResultView.Grid), TestContext.Current.CancellationToken);

    Assert.Equal(LocalPreferences.Default, Store().Load());
  }

  [Fact]
  public void Constructor_BlankPath_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new JsonFileLocalPreferencesStore(" ", NullLogger<JsonFileLocalPreferencesStore>.Instance));
  }

  private JsonFileLocalPreferencesStore Store() => new(FilePath, NullLogger<JsonFileLocalPreferencesStore>.Instance);
}