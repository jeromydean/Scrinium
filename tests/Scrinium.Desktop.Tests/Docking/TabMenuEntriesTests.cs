using Scrinium.Desktop.Docking;

namespace Scrinium.Desktop.Tests.Docking;

public sealed class TabMenuEntriesTests
{
  [Theory]
  [InlineData(TabLocation.MainPane, TabMenuAction.MoveBeside, TabMenuAction.MoveToNewWindow)]
  [InlineData(TabLocation.BesidePane, TabMenuAction.MoveToMainPane, TabMenuAction.MoveToNewWindow)]
  [InlineData(TabLocation.FloatingWindow, TabMenuAction.MoveBeside, TabMenuAction.MoveToMainWindow)]
  public void For_EachLocation_OffersTheMovesThatLeaveIt(TabLocation location, TabMenuAction side, TabMenuAction window)
  {
    IReadOnlyList<TabMenuEntry> entries = TabMenuEntries.For(location, documentCount: 2);

    Assert.Equal([side, window, TabMenuAction.Close, TabMenuAction.CloseOthers], entries.Select(e => e.Action));
    Assert.All(entries, e => Assert.True(e.IsEnabled));
  }

  [Fact]
  public void For_OnlyDocument_CloseOthersIsDisabled()
  {
    IReadOnlyList<TabMenuEntry> entries = TabMenuEntries.For(TabLocation.MainPane, documentCount: 1);

    Assert.False(entries.Single(e => e.Action == TabMenuAction.CloseOthers).IsEnabled);
  }

  [Fact]
  public void For_MainPane_HasTheConceptsWording()
  {
    Assert.Equal(
      ["Move beside", "Move to new window", "Close", "Close others"],
      TabMenuEntries.For(TabLocation.MainPane, 3).Select(e => e.Header));
    Assert.Equal("Move to the main pane", TabMenuEntries.For(TabLocation.BesidePane, 3)[0].Header);
    Assert.Equal("Move to main window", TabMenuEntries.For(TabLocation.FloatingWindow, 3)[1].Header);
  }

  [Fact]
  public void Name_Entry_IsTabMenuAndTheAction()
  {
    Assert.Equal("TabMenuCloseOthers", new TabMenuEntry(TabMenuAction.CloseOthers, "Close others").Name);
  }
}