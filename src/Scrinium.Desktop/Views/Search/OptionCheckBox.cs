using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// A check box that shows what the view model says (SEARCH-23). A click only runs its command: a left-out option is turned off by
/// a click, and flipping the box first would show it as picked.
/// </summary>
public sealed class OptionCheckBox : CheckBox
{
  /// <inheritdoc />
  protected override Type StyleKeyOverride => typeof(CheckBox);

  /// <inheritdoc />
  protected override void Toggle()
  {
    // The command decides.
  }
}