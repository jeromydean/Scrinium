using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Scrinium.Client.Planned;

namespace Scrinium.Desktop.Views;

/// <summary>
/// Marks a control as a planned part (UI-28): setting <c>views:Planned.Feature</c> disables the control,
/// adds the <c>planned</c> class (which <c>--hide-planned</c> hides, see <c>Styles/Controls.axaml</c>),
/// and sets its tooltip, shown even though it is disabled, and its accessible name from the catalog.
/// </summary>
public sealed class Planned : AvaloniaObject
{
  /// <summary>The planned part the control stands for.</summary>
  public static readonly AttachedProperty<PlannedFeature?> FeatureProperty =
    AvaloniaProperty.RegisterAttached<Planned, Control, PlannedFeature?>("Feature");

  static Planned()
  {
    FeatureProperty.Changed.AddClassHandler<Control>(OnFeatureChanged);
  }

  private Planned()
  {
  }

  /// <summary>Returns the planned part <paramref name="control"/> stands for, or <c>null</c>.</summary>
  public static PlannedFeature? GetFeature(Control control)
  {
    ArgumentNullException.ThrowIfNull(control);
    return control.GetValue(FeatureProperty);
  }

  /// <summary>Makes <paramref name="control"/> stand for the planned part <paramref name="value"/>.</summary>
  public static void SetFeature(Control control, PlannedFeature? value)
  {
    ArgumentNullException.ThrowIfNull(control);
    control.SetValue(FeatureProperty, value);
  }

  private static void OnFeatureChanged(Control control, AvaloniaPropertyChangedEventArgs e)
  {
    if (e.NewValue is not PlannedFeature feature)
    {
      return;
    }

    control.IsEnabled = false;
    control.Classes.Add("planned");
    ToolTip.SetTip(control, feature.ToolTip);
    ToolTip.SetShowOnDisabled(control, true);
    AutomationProperties.SetName(control, feature.AccessibleName);
  }
}