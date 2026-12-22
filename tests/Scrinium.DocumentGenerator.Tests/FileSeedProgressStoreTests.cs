using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class FileSeedProgressStoreTests : IDisposable
{
  private readonly string _folder = Path.Combine(Path.GetTempPath(), "scrinium-seed-" + Guid.NewGuid().ToString("N"));

  [Fact]
  public async Task SaveAsync_ThenLoadAsync_GivesTheSameProgress()
  {
    FileSeedProgressStore store = new(_folder);
    SeedProgress progress = new(3, 0.1, 42, 30, Guid.NewGuid(), 41, Guid.NewGuid());

    await store.SaveAsync(progress, TestContext.Current.CancellationToken);
    await store.SaveAsync(progress with { LastNumber = 43 }, TestContext.Current.CancellationToken);

    Assert.Equal(progress with { LastNumber = 43 }, await store.LoadAsync(3, TestContext.Current.CancellationToken));
    Assert.Equal(Path.Combine(_folder, "progress-3.json"), store.PathFor(3));
    Assert.False(File.Exists(store.PathFor(3) + ".tmp"));
  }

  [Fact]
  public async Task LoadAsync_NoFile_GivesNull()
  {
    Assert.Null(await new FileSeedProgressStore(_folder).LoadAsync(1, TestContext.Current.CancellationToken));
  }

  public void Dispose()
  {
    if (Directory.Exists(_folder))
    {
      Directory.Delete(_folder, recursive: true);
    }
  }
}