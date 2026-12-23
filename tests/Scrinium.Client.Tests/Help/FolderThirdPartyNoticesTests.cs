using Scrinium.Client.Help;

namespace Scrinium.Client.Tests.Help;

public sealed class FolderThirdPartyNoticesTests : IDisposable
{
  private readonly string _root = Path.Combine(Path.GetTempPath(), "scrinium-notices-" + Guid.NewGuid().ToString("N"));

  public FolderThirdPartyNoticesTests()
  {
    Directory.CreateDirectory(Path.Combine(_root, "licenses"));
  }

  public void Dispose()
  {
    Directory.Delete(_root, recursive: true);
  }

  [Fact]
  public async Task ListAsync_ReadmeAndLicenses_ListsTheOverviewFirstThenLicensesByName()
  {
    File.WriteAllText(Path.Combine(_root, "README.md"), "# Third-party software");
    File.WriteAllText(Path.Combine(_root, "licenses", "polly.txt"), "BSD");
    File.WriteAllText(Path.Combine(_root, "licenses", "Avalonia.txt"), "MIT");

    IReadOnlyList<ThirdPartyNotice> notices = await new FolderThirdPartyNotices(_root).ListAsync(TestContext.Current.CancellationToken);

    Assert.Equal(
      [new ThirdPartyNotice("Overview", "README.md"), new ThirdPartyNotice("Avalonia.txt", "licenses/Avalonia.txt"), new ThirdPartyNotice("polly.txt", "licenses/polly.txt")],
      notices);
  }

  [Fact]
  public async Task ListAsync_MissingFolder_ReturnsNothing()
  {
    IReadOnlyList<ThirdPartyNotice> notices = await new FolderThirdPartyNotices(Path.Combine(_root, "missing")).ListAsync(TestContext.Current.CancellationToken);

    Assert.Empty(notices);
  }

  [Fact]
  public async Task ReadAsync_ListedNotice_ReturnsItsText()
  {
    File.WriteAllText(Path.Combine(_root, "licenses", "dock.txt"), "The MIT License");
    FolderThirdPartyNotices notices = new(_root);

    string text = await notices.ReadAsync(new ThirdPartyNotice("dock.txt", "licenses/dock.txt"), TestContext.Current.CancellationToken);

    Assert.Equal("The MIT License", text);
  }

  [Theory]
  [InlineData("licenses/../../secret.txt")]
  [InlineData("licenses/missing.txt")]
  [InlineData("C:/Windows/win.ini")]
  public async Task ReadAsync_NotListed_ThrowsArgumentException(string path)
  {
    File.WriteAllText(Path.Combine(_root, "licenses", "dock.txt"), "The MIT License");
    FolderThirdPartyNotices notices = new(_root);

    await Assert.ThrowsAsync<ArgumentException>(() => notices.ReadAsync(new ThirdPartyNotice("x", path), TestContext.Current.CancellationToken));
  }

  [Fact]
  public void Constructor_BlankRoot_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new FolderThirdPartyNotices(" "));
  }

  [Fact]
  public async Task ListAsync_ShippedThirdPartyFolder_ListsTheOverviewAndEveryLicenseFile()
  {
    string shipped = Path.Combine(RepoRoot(), "third-party");

    IReadOnlyList<ThirdPartyNotice> notices = await new FolderThirdPartyNotices(shipped).ListAsync(TestContext.Current.CancellationToken);

    Assert.Equal("Overview", notices[0].Name);
    Assert.Equal(Directory.GetFiles(Path.Combine(shipped, "licenses")).Length + 1, notices.Count);
    Assert.Contains(notices, n => n.Name == "avalonia.txt");
  }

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