using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// UI-38: the rules every side panel follows.
public sealed class SidePanelStateTests
{
  private readonly SidePanelState _panel = new();

  [Fact]
  public void State_New_IsClosedUnpinnedAndCanDock()
  {
    Assert.False(_panel.IsOpen);
    Assert.False(_panel.IsPinned);
    Assert.True(_panel.CanDock);
    Assert.False(_panel.IsDocked);
    Assert.False(_panel.IsFlyout);
  }

  [Fact]
  public void Toggle_Unpinned_OpensAndClosesAFlyout()
  {
    _panel.Toggle();
    Assert.True(_panel.IsFlyout);
    Assert.False(_panel.IsDocked);

    _panel.Toggle();
    Assert.False(_panel.IsOpen);
  }

  [Fact]
  public void Toggle_Docked_HidesItAndTheNextOneDocksItAgain()
  {
    _panel.TogglePin();

    _panel.Toggle();
    Assert.False(_panel.IsOpen);
    Assert.True(_panel.IsPinned);

    _panel.Toggle();
    Assert.True(_panel.IsDocked);
  }

  [Fact]
  public void Dismiss_Flyout_ClosesItAndSaysSo()
  {
    _panel.Toggle();

    Assert.True(_panel.Dismiss());

    Assert.False(_panel.IsOpen);
    Assert.False(_panel.Dismiss());
  }

  [Fact]
  public void Dismiss_Docked_DoesNothing()
  {
    _panel.TogglePin();

    Assert.False(_panel.Dismiss());

    Assert.True(_panel.IsDocked);
  }

  [Fact]
  public void TogglePin_Flyout_DocksItOpen()
  {
    _panel.Toggle();

    _panel.TogglePin();

    Assert.True(_panel.IsDocked);
  }

  [Fact]
  public void TogglePin_Docked_LeavesItOpenAsAFlyout()
  {
    _panel.TogglePin();

    _panel.TogglePin();

    Assert.True(_panel.IsFlyout);
    Assert.False(_panel.IsPinned);
  }

  // UI-44: the filters.
  [Fact]
  public void TogglePin_PanelThatCantDock_StaysAFlyoutAndUnpinned()
  {
    SidePanelState panel = new() { CanDock = false };
    panel.Toggle();

    panel.TogglePin();

    Assert.True(panel.IsFlyout);
    Assert.False(panel.IsPinned);
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void Restore_AnyPin_DocksOpenOrCloses(bool pinned)
  {
    _panel.Toggle();

    _panel.Restore(pinned);

    Assert.Equal(pinned, _panel.IsPinned);
    Assert.Equal(pinned, _panel.IsDocked);
    Assert.Equal(pinned, _panel.IsOpen);
  }

  [Fact]
  public void Restore_PinnedPanelThatCantDock_StaysClosedAndUnpinned()
  {
    SidePanelState panel = new() { CanDock = false };

    panel.Restore(true);

    Assert.False(panel.IsOpen);
    Assert.False(panel.IsPinned);
  }

  [Fact]
  public void Toggle_Flyout_RaisesIsOpenIsDockedAndIsFlyout()
  {
    List<string?> changed = [];
    _panel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    _panel.Toggle();

    Assert.Contains(nameof(SidePanelState.IsOpen), changed);
    Assert.Contains(nameof(SidePanelState.IsDocked), changed);
    Assert.Contains(nameof(SidePanelState.IsFlyout), changed);
  }
}