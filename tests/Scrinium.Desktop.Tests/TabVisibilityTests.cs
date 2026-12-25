using Scrinium.Desktop.Docking;

namespace Scrinium.Desktop.Tests;

public sealed class TabVisibilityTests
{
  [Fact]
  public void ShowsStrip_NoDockables_IsFalse()
  {
    Assert.False(TabVisibility.ShowsStrip(null));
    Assert.False(TabVisibility.ShowsStrip([]));
  }

  [Fact]
  public void ShowsStrip_AnythingButTheSearch_IsTrue()
  {
    Assert.True(TabVisibility.ShowsStrip([new object()]));
  }
}