using Avalonia;
using Avalonia.Controls;
using Scrinium.Client.Planned;

namespace Scrinium.Desktop.Views;

/// <summary>
/// A planned panel section (UI-28). Set <see cref="Feature"/>; the section shows its heading, PLAN tag
/// and description, and takes the planned look, tooltip and accessible name like any planned control.
/// </summary>
public sealed partial class PlannedSection : UserControl
{
  /// <summary>The planned part the section stands for.</summary>
  public static readonly StyledProperty<PlannedFeature?> FeatureProperty =
    AvaloniaProperty.Register<PlannedSection, PlannedFeature?>(nameof(Feature));

  public PlannedSection()
  {
    InitializeComponent();
  }

  /// <summary>The planned part the section stands for.</summary>
  public PlannedFeature? Feature
  {
    get => GetValue(FeatureProperty);
    set => SetValue(FeatureProperty, value);
  }

  protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
  {
    ArgumentNullException.ThrowIfNull(change);
    base.OnPropertyChanged(change);
    if (change.Property == FeatureProperty)
    {
      DataContext = Feature;
      Planned.SetFeature(this, Feature);
    }
  }
}