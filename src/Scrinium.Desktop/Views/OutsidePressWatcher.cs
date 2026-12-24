using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views;

/// <summary>
/// Tells a flyout about mouse presses elsewhere in the app (UI-38), in any of its windows, while it is open. The press is
/// seen on its way down, handled or not, and never marked handled, so it still does its own job. The panel, whatever was
/// opened from it (pickers, menus, calendars) and its own toggles (<see cref="SidePanel.ToggleOfProperty"/>) are not
/// elsewhere. <c>Popup.IsLightDismissEnabled</c> isn't used: it would close the panel under its toggle's click.
/// </summary>
public sealed class OutsidePressWatcher
{
  private readonly Control _panel;
  private readonly SidePanelState _state;
  private readonly Action _pressed;
  private IDisposable? _subscription;

  /// <param name="panel">The panel's control.</param>
  /// <param name="state">The panel's state; it is watched for while it is a flyout.</param>
  /// <param name="pressed">Called on a press elsewhere.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public OutsidePressWatcher(Control panel, SidePanelState state, Action pressed)
  {
    ArgumentNullException.ThrowIfNull(panel);
    ArgumentNullException.ThrowIfNull(state);
    ArgumentNullException.ThrowIfNull(pressed);
    _panel = panel;
    _state = state;
    _pressed = pressed;
  }

  /// <summary>Starts or stops watching to match the panel's state.</summary>
  public void Update()
  {
    if (!_state.IsFlyout)
    {
      Stop();
      return;
    }

    _subscription ??= InputElement.PointerPressedEvent.AddClassHandler<TopLevel>(OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
  }

  /// <summary>Stops watching (the panel's view is gone).</summary>
  public void Stop()
  {
    _subscription?.Dispose();
    _subscription = null;
  }

  private void OnPressed(TopLevel topLevel, PointerPressedEventArgs e)
  {
    if (_state.IsFlyout && e.Source is Visual source && !IsInside(source, e))
    {
      _pressed();
    }
  }

  private bool IsInside(Visual source, PointerPressedEventArgs e)
  {
    // By place first: an open picker lays a transparent layer over its window, which takes the press meant for the panel
    // under it.
    if (_panel.IsEffectivelyVisible
      && ReferenceEquals(TopLevel.GetTopLevel(_panel), TopLevel.GetTopLevel(source))
      && new Rect(_panel.Bounds.Size).Contains(e.GetPosition(_panel)))
    {
      return true;
    }

    // Logical ancestors lead from a popup to the control that opened it, whether the popup is a window of its own or not.
    // They are followed from each visual ancestor, because parts of a template may have no logical parent.
    return source.GetSelfAndVisualAncestors().OfType<ILogical>()
      .SelectMany(v => v.GetSelfAndLogicalAncestors())
      .OfType<Control>()
      .Any(c => ReferenceEquals(c, _panel) || ReferenceEquals(SidePanel.GetToggleOf(c), _state));
  }
}