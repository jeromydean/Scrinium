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
  [InlineData(Key.F3, ViewerKeyAction.FindNext)]
  [InlineData(Key.F, ViewerKeyAction.None)]
  public void FromKey_Key_MapsToAction(Key key, ViewerKeyAction expected)
  {
    Assert.Equal(expected, ViewerKeys.FromKey(key));
  }

  [Theory]
  [InlineData(Key.F3, KeyModifiers.Shift, ViewerKeyAction.FindPrevious)]
  [InlineData(Key.F, KeyModifiers.Control, ViewerKeyAction.FocusFind)]
  [InlineData(Key.OemPlus, KeyModifiers.Control, ViewerKeyAction.ZoomIn)]
  [InlineData(Key.Add, KeyModifiers.Control, ViewerKeyAction.ZoomIn)]
  [InlineData(Key.OemPlus, KeyModifiers.Control | KeyModifiers.Shift, ViewerKeyAction.ZoomIn)]
  [InlineData(Key.OemMinus, KeyModifiers.Control, ViewerKeyAction.ZoomOut)]
  [InlineData(Key.Subtract, KeyModifiers.Control, ViewerKeyAction.ZoomOut)]
  [InlineData(Key.D0, KeyModifiers.Control, ViewerKeyAction.ResetZoom)]
  [InlineData(Key.NumPad0, KeyModifiers.Control, ViewerKeyAction.ResetZoom)]
  [InlineData(Key.A, KeyModifiers.Control, ViewerKeyAction.None)]
  [InlineData(Key.C, KeyModifiers.Control, ViewerKeyAction.None)]
  [InlineData(Key.Left, KeyModifiers.Control, ViewerKeyAction.None)]
  [InlineData(Key.Left, KeyModifiers.Shift, ViewerKeyAction.None)]
  [InlineData(Key.F3, KeyModifiers.Alt, ViewerKeyAction.None)]
  public void FromKey_KeyWithModifiers_MapsToAction(Key key, KeyModifiers modifiers, ViewerKeyAction expected)
  {
    Assert.Equal(expected, ViewerKeys.FromKey(key, modifiers));
  }

  [Theory]
  [InlineData("ArrowLeft", ViewerKeyAction.Previous)]
  [InlineData("PageUp", ViewerKeyAction.Previous)]
  [InlineData("ArrowRight", ViewerKeyAction.Next)]
  [InlineData("PageDown", ViewerKeyAction.Next)]
  [InlineData("Home", ViewerKeyAction.First)]
  [InlineData("End", ViewerKeyAction.Last)]
  [InlineData("Escape", ViewerKeyAction.BackToSearch)]
  [InlineData("F3", ViewerKeyAction.FindNext)]
  [InlineData("Shift+F3", ViewerKeyAction.FindPrevious)]
  [InlineData("Control+Plus", ViewerKeyAction.ZoomIn)]
  [InlineData("Control+WheelUp", ViewerKeyAction.ZoomIn)]
  [InlineData("Control+Minus", ViewerKeyAction.ZoomOut)]
  [InlineData("Control+WheelDown", ViewerKeyAction.ZoomOut)]
  [InlineData("Control+0", ViewerKeyAction.ResetZoom)]
  [InlineData("Control+F", ViewerKeyAction.FocusFind)]
  [InlineData("Control+a", ViewerKeyAction.None)]
  [InlineData("arrowleft", ViewerKeyAction.None)]
  [InlineData("", ViewerKeyAction.None)]
  [InlineData(null, ViewerKeyAction.None)]
  public void FromBrowserKey_DomKey_MapsToAction(string? key, ViewerKeyAction expected)
  {
    Assert.Equal(expected, ViewerKeys.FromBrowserKey(key));
  }
}