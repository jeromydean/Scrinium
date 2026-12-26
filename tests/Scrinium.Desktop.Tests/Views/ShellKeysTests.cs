using Avalonia.Input;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests.Views;

public sealed class ShellKeysTests
{
  private const KeyModifiers CtrlShift = KeyModifiers.Control | KeyModifiers.Shift;

  [Theory]
  [InlineData(Key.D1, KeyModifiers.Control, ShellAction.Home)]
  [InlineData(Key.NumPad1, KeyModifiers.Control, ShellAction.Home)]
  [InlineData(Key.D2, KeyModifiers.Control, ShellAction.Search)]
  [InlineData(Key.D3, KeyModifiers.Control, ShellAction.OpenDocuments)]
  [InlineData(Key.D4, KeyModifiers.Control, ShellAction.Processing)]
  [InlineData(Key.D5, KeyModifiers.Control, ShellAction.Admin)]
  [InlineData(Key.OemComma, KeyModifiers.Control, ShellAction.Preferences)]
  [InlineData(Key.U, KeyModifiers.Control, ShellAction.Upload)]
  [InlineData(Key.OemQuestion, KeyModifiers.Control, ShellAction.Shortcuts)]
  [InlineData(Key.F, CtrlShift, ShellAction.Filters)]
  [InlineData(Key.D1, CtrlShift, ShellAction.ListView)]
  [InlineData(Key.D2, CtrlShift, ShellAction.TableView)]
  [InlineData(Key.D3, CtrlShift, ShellAction.GridView)]
  [InlineData(Key.X, CtrlShift, ShellAction.ClearFilters)]
  [InlineData(Key.D1, KeyModifiers.None, ShellAction.None)]
  [InlineData(Key.X, KeyModifiers.Control, ShellAction.None)]
  [InlineData(Key.U, CtrlShift, ShellAction.None)]
  [InlineData(Key.D1, KeyModifiers.Control | KeyModifiers.Alt, ShellAction.None)]
  public void FromKey_KeyWithModifiers_MapsToAction(Key key, KeyModifiers modifiers, ShellAction expected)
  {
    Assert.Equal(expected, ShellKeys.FromKey(key, modifiers));
  }

  [Theory]
  [InlineData("Control+1", ShellAction.Home)]
  [InlineData("Control+2", ShellAction.Search)]
  [InlineData("Control+3", ShellAction.OpenDocuments)]
  [InlineData("Control+4", ShellAction.Processing)]
  [InlineData("Control+5", ShellAction.Admin)]
  [InlineData("Control+Comma", ShellAction.Preferences)]
  [InlineData("Control+U", ShellAction.Upload)]
  [InlineData("Control+Slash", ShellAction.Shortcuts)]
  [InlineData("Control+Shift+F", ShellAction.Filters)]
  public void FromBrowserKey_AppKey_IsTheSameKeyPress(string name, ShellAction expected)
  {
    KeyGesture? gesture = ShellKeys.FromBrowserKey(name);

    Assert.NotNull(gesture);
    Assert.Equal(expected, ShellKeys.FromKey(gesture.Key, gesture.KeyModifiers));
  }

  [Theory]
  [InlineData("Control+W", TabGesture.CloseActive)]
  [InlineData("Control+F4", TabGesture.CloseActive)]
  [InlineData("Control+Tab", TabGesture.Next)]
  [InlineData("Control+Shift+Tab", TabGesture.Previous)]
  public void FromBrowserKey_TabKey_IsTheSameKeyPress(string name, TabGesture expected)
  {
    KeyGesture? gesture = ShellKeys.FromBrowserKey(name);

    Assert.NotNull(gesture);
    Assert.Equal(expected, MainWindow.TabGestureOf(gesture.Key, gesture.KeyModifiers));
  }

  [Theory]
  [InlineData("T")]
  [InlineData("Control+F")]
  [InlineData("")]
  [InlineData(null)]
  public void FromBrowserKey_OtherKey_IsNull(string? name)
  {
    Assert.Null(ShellKeys.FromBrowserKey(name));
  }
}