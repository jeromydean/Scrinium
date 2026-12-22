namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class ProcessTreeTests
{
  [Fact]
  public void WithDescendants_WebViewProcesses_FindsChildrenAndGrandchildrenOnly()
  {
    ProcessLink[] processes =
    [
      new(10, 1), // the app
      new(20, 10), // browser
      new(21, 20), // renderer
      new(22, 20), // GPU
      new(30, 1), // another app
      new(31, 30),
    ];

    Assert.Equal(new HashSet<int> { 10, 20, 21, 22 }, ProcessTree.WithDescendants(processes, 10));
  }

  [Fact]
  public void WithDescendants_NoChildren_IsTheRootAlone()
  {
    Assert.Equal(new HashSet<int> { 10 }, ProcessTree.WithDescendants([new(30, 1)], 10));
  }

  [Fact]
  public void WithDescendants_ReusedIdsFormALoop_CountsEachOnce()
  {
    ProcessLink[] processes = [new(20, 10), new(10, 20), new(5, 5)];

    Assert.Equal(new HashSet<int> { 10, 20 }, ProcessTree.WithDescendants(processes, 10));
  }

  [Fact]
  public void WithDescendants_NullProcesses_Throws()
  {
    // null! on purpose: the guard against a caller without nullable checks is what is tested.
    Assert.Throws<ArgumentNullException>(() => ProcessTree.WithDescendants(null!, 10));
  }
}