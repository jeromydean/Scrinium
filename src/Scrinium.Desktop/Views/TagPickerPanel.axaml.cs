using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views;

/// <summary>
/// The tag picker (POC-5 decision 11): filter box, list and the Create "…" entry. Its data context is a
/// <see cref="Client.ViewModels.TagPickerViewModel"/>. A host that shows its own list (bulk Tag's tri-state
/// options) puts it in <see cref="ListContent"/>, in place of the matches. The code-behind keeps the keyboard focus in
/// the picker while a tag is created: on Create, then back in the text box (UI-31).
/// </summary>
public sealed partial class TagPickerPanel : UserControl
{
  /// <summary>Content shown in place of the list of matches; <c>null</c> shows the matches.</summary>
  public static readonly StyledProperty<object?> ListContentProperty =
    AvaloniaProperty.Register<TagPickerPanel, object?>(nameof(ListContent));

  public TagPickerPanel()
  {
    InitializeComponent();
    PickerKeys.Attach(this);
    AddHandler(KeyDownEvent, OnPickerKeyDown, RoutingStrategies.Bubble);
  }

  private TagPickerViewModel? _picker;

  protected override void OnDataContextChanged(EventArgs e)
  {
    base.OnDataContextChanged(e);
    if (_picker is not null)
    {
      _picker.PropertyChanged -= OnPickerPropertyChanged;
    }

    _picker = DataContext as TagPickerViewModel;
    if (_picker is not null)
    {
      _picker.PropertyChanged += OnPickerPropertyChanged;
    }
  }

  // The entry that started creating is hidden and the text box disabled, so the focus would be lost.
  private void OnPickerPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(TagPickerViewModel.IsCreating) && _picker is { } picker && IsEffectivelyVisible)
    {
      PickerKeys.FocusWhenOpen(picker.IsCreating ? TagPickerConfirmCreate : TagPickerFilterBox);
    }
  }

  // Escape while choosing the new tag's colour goes back to the list; the picker's host closes on the next one.
  private void OnPickerKeyDown(object? sender, KeyEventArgs e)
  {
    if (e.Key == Key.Escape && _picker is { IsCreating: true } picker)
    {
      picker.CancelCreateCommand.Execute(null);
      e.Handled = true;
    }
  }

  /// <summary>Content shown in place of the list of matches; <c>null</c> shows the matches.</summary>
  public object? ListContent
  {
    get => GetValue(ListContentProperty);
    set => SetValue(ListContentProperty, value);
  }

  /// <summary>Gives the filter box the keyboard focus (when the picker opens).</summary>
  public void FocusFilter() => PickerKeys.FocusWhenOpen(TagPickerFilterBox);
}