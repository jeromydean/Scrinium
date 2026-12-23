using Avalonia;
using Avalonia.Controls;

namespace Scrinium.Desktop.Views;

/// <summary>
/// The tag picker (POC-5 decision 11): filter box, list and the Create "…" entry. Its data context is a
/// <see cref="Client.ViewModels.TagPickerViewModel"/>. A host that shows its own list (bulk Tag's tri-state
/// options) puts it in <see cref="ListContent"/>, in place of the matches.
/// </summary>
public sealed partial class TagPickerPanel : UserControl
{
  /// <summary>Content shown in place of the list of matches; <c>null</c> shows the matches.</summary>
  public static readonly StyledProperty<object?> ListContentProperty =
    AvaloniaProperty.Register<TagPickerPanel, object?>(nameof(ListContent));

  public TagPickerPanel()
  {
    InitializeComponent();
  }

  /// <summary>Content shown in place of the list of matches; <c>null</c> shows the matches.</summary>
  public object? ListContent
  {
    get => GetValue(ListContentProperty);
    set => SetValue(ListContentProperty, value);
  }

  /// <summary>Gives the filter box the keyboard focus (when the picker opens).</summary>
  public void FocusFilter() => TagPickerFilterBox.Focus();
}