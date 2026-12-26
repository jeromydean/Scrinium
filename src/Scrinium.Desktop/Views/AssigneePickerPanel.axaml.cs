using Avalonia.Controls;

namespace Scrinium.Desktop.Views;

/// <summary>The people and groups to assign documents to (WORK-1). Its data context is a <see cref="Client.ViewModels.AssigneePickerViewModel"/>.</summary>
public sealed partial class AssigneePickerPanel : UserControl
{
  public AssigneePickerPanel()
  {
    InitializeComponent();
    PickerKeys.Attach(this);
  }

  /// <summary>Gives the text box the keyboard focus once the popup is laid out.</summary>
  public void FocusFilter() => PickerKeys.FocusWhenOpen(AssigneeFilterBox);
}