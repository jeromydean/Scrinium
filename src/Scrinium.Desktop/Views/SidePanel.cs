using Avalonia;
using Avalonia.Controls;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views;

/// <summary>
/// Marks the controls that open and close a side panel (UI-38). A press on one isn't a click elsewhere
/// (<see cref="OutsidePressWatcher"/>): the press would close the flyout and the click open it again.
/// </summary>
public static class SidePanel
{
  /// <summary>The panel a button or menu entry opens and closes.</summary>
  public static readonly AttachedProperty<SidePanelState?> ToggleOfProperty =
    AvaloniaProperty.RegisterAttached<Control, SidePanelState?>("ToggleOf", typeof(SidePanel));

  /// <summary>How much of the area a flyout lies over always stays free, so there is somewhere to click.</summary>
  public const double FreeWidth = 40;

  /// <summary>Returns the panel <paramref name="control"/> opens and closes, or <c>null</c>.</summary>
  public static SidePanelState? GetToggleOf(Control control)
  {
    ArgumentNullException.ThrowIfNull(control);
    return control.GetValue(ToggleOfProperty);
  }

  /// <summary>Sets the panel <paramref name="control"/> opens and closes.</summary>
  public static void SetToggleOf(Control control, SidePanelState? value)
  {
    ArgumentNullException.ThrowIfNull(control);
    control.SetValue(ToggleOfProperty, value);
  }

  /// <summary>Whether the keyboard focus is on a control that opens and closes <paramref name="panel"/>.</summary>
  /// <param name="view">A control in the window to look in.</param>
  /// <param name="panel">The panel.</param>
  public static bool IsToggleFocused(Visual view, SidePanelState panel)
  {
    ArgumentNullException.ThrowIfNull(view);
    ArgumentNullException.ThrowIfNull(panel);
    return TopLevel.GetTopLevel(view)?.FocusManager?.GetFocusedElement() is Control focused
      && ReferenceEquals(GetToggleOf(focused), panel);
  }

  /// <summary>Returns a flyout's width: the panel's own, but leaving <see cref="FreeWidth"/> of the area free.</summary>
  /// <param name="width">The panel's own width.</param>
  /// <param name="areaWidth">The width of the area it lies over.</param>
  public static double FlyoutWidth(double width, double areaWidth) => Math.Clamp(areaWidth - FreeWidth, 0, width);
}