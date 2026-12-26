using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class BundleTallyTests
{
  private readonly BundleTally _tally = new();

  [Fact]
  public void Finished_NothingStarted_IsZero()
  {
    Assert.Equal(0, _tally.Finished(allStarted: false));
    Assert.Equal(0, _tally.Finished(allStarted: true));
  }

  [Fact]
  public void Finished_SomeFilesOfTheBundleReady_DoesNotCountIt()
  {
    Start(1, 1, 1, 4);
    _tally.FileReady(1);
    _tally.FileReady(1);

    Assert.Equal(0, _tally.Finished(allStarted: true));

    _tally.FileReady(1);

    Assert.Equal(1, _tally.Finished(allStarted: true));
  }

  [Fact]
  public void Finished_LastGroupMayGetMoreFiles_CountsItOnlyWhenAllStarted()
  {
    Start(1);
    _tally.FileReady(1);

    Assert.Equal(0, _tally.Finished(allStarted: false));
    Assert.Equal(1, _tally.Finished(allStarted: true));

    Start(1);

    Assert.Equal(0, _tally.Finished(allStarted: true));
  }

  [Fact]
  public void Finished_AFileNeverBecomesReady_LeavesItsBundleOut()
  {
    Start(1, 1, 3);
    _tally.FileReady(1);
    _tally.FileReady(3);

    Assert.Equal(1, _tally.Finished(allStarted: true));
  }

  [Fact]
  public void FileReady_GroupWithoutOpenFiles_Throws()
  {
    Assert.Throws<ArgumentException>(() => _tally.FileReady(1));
  }

  private void Start(params int[] groups)
  {
    foreach (int group in groups)
    {
      _tally.FileStarted(group);
    }
  }
}