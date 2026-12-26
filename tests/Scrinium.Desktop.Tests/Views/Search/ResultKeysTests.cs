using Avalonia.Input;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests.Views.Search;

public sealed class ResultKeysTests
{
  private const KeyModifiers CtrlShift = KeyModifiers.Control | KeyModifiers.Shift;

  [Theory]
  [InlineData(Key.Enter, KeyModifiers.None, ResultKeyAction.Open)]
  [InlineData(Key.Enter, KeyModifiers.Control, ResultKeyAction.OpenBeside)]
  [InlineData(Key.Enter, KeyModifiers.Shift, ResultKeyAction.OpenInNewWindow)]
  [InlineData(Key.Space, KeyModifiers.None, ResultKeyAction.Tick)]
  [InlineData(Key.Space, KeyModifiers.Shift, ResultKeyAction.TickRange)]
  [InlineData(Key.Space, KeyModifiers.Control, ResultKeyAction.None)]
  [InlineData(Key.A, KeyModifiers.Control, ResultKeyAction.TickAll)]
  [InlineData(Key.A, CtrlShift, ResultKeyAction.ClearTicks)]
  [InlineData(Key.A, KeyModifiers.None, ResultKeyAction.None)]
  [InlineData(Key.T, KeyModifiers.None, ResultKeyAction.Tag)]
  [InlineData(Key.T, KeyModifiers.Shift, ResultKeyAction.AddLastTag)]
  [InlineData(Key.T, KeyModifiers.Control, ResultKeyAction.None)]
  [InlineData(Key.Y, KeyModifiers.None, ResultKeyAction.SetType)]
  [InlineData(Key.Z, KeyModifiers.Control, ResultKeyAction.Undo)]
  [InlineData(Key.Escape, KeyModifiers.None, ResultKeyAction.Dismiss)]
  [InlineData(Key.Down, KeyModifiers.None, ResultKeyAction.None)]
  public void FromKey_KeyWithModifiers_MapsToAction(Key key, KeyModifiers modifiers, ResultKeyAction expected)
  {
    Assert.Equal(expected, ResultKeys.FromKey(key, modifiers));
  }
}