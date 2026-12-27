using Microsoft.Extensions.Logging.Abstractions;
using Scrinium.Client.Preferences;
using Scrinium.Client.Viewing;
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

  // PREF-1: every field.
  [Fact]
  public async Task SaveAsyncThenLoad_EveryField_RoundTrips()
  {
    LocalPreferences saved = new(ResultView.Table, ThemePreference.Dark, SearchSortField.Title, true, ViewerZoom.ActualSize, true, false)
    {
      TableColumns = new ResultTableColumnWidths(60, 90, 300, 150, 140, 200, 100, 110, 70, 160, 120),
    };

    await Store().SaveAsync(saved, TestContext.Current.CancellationToken);

    Assert.Equal(saved, Store().Load());
  }

  [Fact]
  public async Task SaveAsync_EveryField_WritesCamelCaseNamesAndEnumNames()
  {
    await Store().SaveAsync(new LocalPreferences(Theme: ThemePreference.Light, DefaultZoom: ViewerZoom.FitPage), TestContext.Current.CancellationToken);

    string json = await File.ReadAllTextAsync(FilePath, TestContext.Current.CancellationToken);
    Assert.Contains("\"theme\": \"Light\"", json, StringComparison.Ordinal);
    Assert.Contains("\"defaultZoom\": \"FitPage\"", json, StringComparison.Ordinal);
    Assert.Contains("\"pageStripPinned\": true", json, StringComparison.Ordinal);
  }

  [Fact]
  public async Task Load_OneFieldFileFromUI30_GivesTheOtherFieldsTheirDefaults()
  {
    await WriteAsync("""{"view":"Grid"}""");

    Assert.Equal(new LocalPreferences(ResultView.Grid), Store().Load());
  }

  [Fact]
  public async Task Load_OneFieldInvalid_KeepsTheOthers()
  {
    await WriteAsync("""{"theme":"Neon","view":"Grid"}""");

    LocalPreferences loaded = Store().Load();

    Assert.Equal(ResultView.Grid, loaded.View);
    Assert.Equal(ThemePreference.System, loaded.Theme);
  }

  [Theory]
  [InlineData("""{"theme":"1","view":"Table"}""")]
  [InlineData("""{"theme":1,"view":"Table"}""")]
  [InlineData("""{"theme":"dark","view":"Table"}""")]
  [InlineData("""{"theme":null,"view":"Table"}""")]
  public async Task Load_EnumNotAnExactName_IsRejected(string content)
  {
    await WriteAsync(content);

    Assert.Equal(new LocalPreferences(ResultView.Table), Store().Load());
  }

  [Theory]
  [InlineData("""{"inspectorPinned":"true","pageStripPinned":false}""")]
  [InlineData("""{"inspectorPinned":1,"pageStripPinned":false}""")]
  public async Task Load_BoolNotJsonTrueOrFalse_IsRejected(string content)
  {
    await WriteAsync(content);

    Assert.Equal(new LocalPreferences(PageStripPinned: false), Store().Load());
  }

  // UI-47: one bad width doesn't lose the others.
  [Theory]
  [InlineData("\"wide\"")]
  [InlineData("79")]
  [InlineData("601")]
  [InlineData("120.5")]
  [InlineData("true")]
  public async Task Load_ColumnWidthInvalid_GivesItsDefaultAndKeepsTheOthers(string tags)
  {
    await WriteAsync($$$"""{"view":"Table","tableColumns":{"tags":{{{tags}}},"author":90,"due":null,"title":400}}""");

    LocalPreferences loaded = Store().Load();

    Assert.Equal(ResultView.Table, loaded.View);
    Assert.Equal(new ResultTableColumnWidths(Author: 90), loaded.TableColumns);
  }

  [Fact]
  public async Task Load_ColumnWidthsNotAnObject_GivesTheDefaults()
  {
    await WriteAsync("""{"view":"Grid","tableColumns":[100]}""");

    Assert.Equal(new LocalPreferences(ResultView.Grid), Store().Load());
  }

  // UI-38: only Pages is pinned on a first start.
  [Fact]
  public void Load_NoFile_PinsOnlyThePageStrip()
  {
    LocalPreferences loaded = Store().Load();

    Assert.True(loaded.PageStripPinned);
    Assert.False(loaded.InspectorPinned);
  }

  [Theory]
  [InlineData("""{"inspectorPinned":true}""", true, true)]
  [InlineData("""{"pageStripPinned":false}""", false, false)]
  [InlineData("""{"pageStripPinned":"no"}""", false, true)]
  [InlineData("""{"inspectorPinned":1}""", false, true)]
  public async Task Load_OnePin_ReadsItAndFallsBackWhenInvalid(string content, bool inspector, bool pages)
  {
    await WriteAsync(content);

    Assert.Equal(new LocalPreferences(InspectorPinned: inspector, PageStripPinned: pages), Store().Load());
  }

  [Fact]
  public async Task Load_UnknownProperties_AreIgnored()
  {
    await WriteAsync("""{"pageSize":25,"dashboard":{"a":1},"defaultZoom":"FitPage"}""");

    Assert.Equal(new LocalPreferences(DefaultZoom: ViewerZoom.FitPage), Store().Load());
  }

  [Theory]
  [InlineData("\"Grid\"")]
  [InlineData("42")]
  [InlineData("true")]
  public async Task Load_RootNotAnObject_ReturnsTheDefaults(string content)
  {
    await WriteAsync(content);

    Assert.Equal(LocalPreferences.Default, Store().Load());
  }

  [Fact]
  public async Task Load_RelevanceDescending_LoadsAscending()
  {
    await WriteAsync("""{"defaultSortField":"Relevance","defaultSortDescending":true}""");

    LocalPreferences loaded = Store().Load();

    Assert.Equal(SearchSortField.Relevance, loaded.DefaultSortField);
    Assert.False(loaded.DefaultSortDescending);
  }

  [Fact]
  public async Task Load_TitleDescending_KeepsTheDirection()
  {
    await WriteAsync("""{"defaultSortField":"Title","defaultSortDescending":true}""");

    Assert.Equal(new LocalPreferences(DefaultSortField: SearchSortField.Title, DefaultSortDescending: true), Store().Load());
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

  private async Task WriteAsync(string content)
  {
    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!); // FilePath always has a folder.
    await File.WriteAllTextAsync(FilePath, content, TestContext.Current.CancellationToken);
  }

  private JsonFileLocalPreferencesStore Store() => new(FilePath, NullLogger<JsonFileLocalPreferencesStore>.Instance);
}