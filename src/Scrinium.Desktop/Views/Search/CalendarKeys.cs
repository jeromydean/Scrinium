using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Scrinium.Desktop.Views.Search;

/// <summary>Keeps the Escape that closes a date picker's calendar from closing the panel or list it is in too (UI-38).</summary>
public static class CalendarKeys
{
  /// <summary>Attaches to <paramref name="picker"/>, which closes its calendar on Escape but doesn't mark the key handled.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="picker"/> is null.</exception>
  public static void KeepEscape(CalendarDatePicker picker)
  {
    ArgumentNullException.ThrowIfNull(picker);
    bool wasOpen = false;
    picker.AddHandler(InputElement.KeyDownEvent, (_, e) => wasOpen = e.Key == Key.Escape && picker.IsDropDownOpen, RoutingStrategies.Tunnel);
    picker.AddHandler(InputElement.KeyDownEvent, (_, e) =>
    {
      if (wasOpen && e.Key == Key.Escape)
      {
        picker.IsDropDownOpen = false;
        e.Handled = true;
      }
    }, RoutingStrategies.Bubble);
  }
}