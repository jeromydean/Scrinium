using Avalonia.Controls.Primitives;

namespace Scrinium.Desktop.Views.Search;

/// <summary>A tag chip's toggle button that shows what the view model says, like <see cref="OptionCheckBox"/>.</summary>
public sealed class OptionToggleButton : ToggleButton
{
  /// <inheritdoc />
  protected override Type StyleKeyOverride => typeof(ToggleButton);

  /// <inheritdoc />
  protected override void Toggle()
  {
    // The command decides.
  }
}