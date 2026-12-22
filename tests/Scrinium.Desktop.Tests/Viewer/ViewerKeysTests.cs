using Avalonia.Input;
using Scrinium.Desktop.Viewer;

namespace Scrinium.Desktop.Tests.Viewer;

public class ViewerKeysTests
{
  [Theory]
  [InlineData(Key.Left, ViewerKeyAction.Previous)]
  [InlineData(Key.PageUp, ViewerKeyAction.Previous)]
  [InlineData(Key.Right, ViewerKeyAction.Next)]
  [InlineData(Key.PageDown, ViewerKeyAction.Next)]
  [InlineData(Key.Home, ViewerKeyAction.First)]
  [InlineData(Key.End, ViewerKeyAction.Last)]
  [InlineData(Key.Escape, ViewerKeyAction.BackToSearch)]
  [InlineData(Key.A, ViewerKeyAction.None)]
  [InlineData(Key.Enter, ViewerKeyAction.None)]
  public void FromKey_Key_MapsToAction(Key key, ViewerKeyAction expected)
  {
    Assert.Equal(expected, ViewerKeys.FromKey(key));
  }

  [Theory]
  [InlineData("ArrowLeft", ViewerKeyAction.Previous)]
  [InlineData("PageUp", ViewerKeyAction.Previous)]
  [InlineData("ArrowRight", ViewerKeyAction.Next)]
  [InlineData("PageDown", ViewerKeyAction.Next)]
  [InlineData("Home", ViewerKeyAction.First)]
  [InlineData("End", ViewerKeyAction.Last)]
  [InlineData("Escape", ViewerKeyAction.BackToSearch)]
  [InlineData("arrowleft", ViewerKeyAction.None)]
  [InlineData("", ViewerKeyAction.None)]
  [InlineData(null, ViewerKeyAction.None)]
  public void FromBrowserKey_DomKey_MapsToAction(string? key, ViewerKeyAction expected)
  {
    Assert.Equal(expected, ViewerKeys.FromBrowserKey(key));
  }
}