using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Scrinium.Desktop.Views;

/// <summary>The keys every picker shares (UI-31): Down and Up move the focus from the text box through the entries, and back.</summary>
public static class PickerKeys
{
  /// <summary>Adds the keys to a picker.</summary>
  /// <param name="picker">The control holding the text box and the entries.</param>
  /// <exception cref="ArgumentNullException"><paramref name="picker"/> is null.</exception>
  public static void Attach(Control picker)
  {
    ArgumentNullException.ThrowIfNull(picker);

    // Tunnel: the list's scroll viewer would otherwise take the arrows for itself.
    picker.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
  }

  /// <summary>Gives a picker's text box the focus once the popup it is in is laid out.</summary>
  /// <param name="box">The text box.</param>
  /// <exception cref="ArgumentNullException"><paramref name="box"/> is null.</exception>
  public static void FocusWhenOpen(Control box)
  {
    ArgumentNullException.ThrowIfNull(box);
    Dispatcher.UIThread.Post(() => box.Focus(), DispatcherPriority.Input);
  }

  private static void OnKeyDown(object? sender, KeyEventArgs e)
  {
    if (sender is not Control picker || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Down or Key.Up))
    {
      return;
    }

    List<Control> stops = [.. picker.GetVisualDescendants().OfType<Control>().Where(c => c is TextBox or Button && c.Focusable && c.IsEffectivelyVisible && c.IsEffectivelyEnabled)];
    int current = stops.FindIndex(c => c.IsKeyboardFocusWithin);
    int next = current + (e.Key == Key.Down ? 1 : -1);
    if (current >= 0 && next >= 0 && next < stops.Count)
    {
      stops[next].Focus(NavigationMethod.Directional);
    }

    e.Handled = true;
  }
}