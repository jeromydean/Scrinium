using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Preferences;

/// <summary>The Preferences screen (PREF-1). Its data context is a <see cref="Client.ViewModels.PreferencesViewModel"/>.</summary>
public sealed partial class PreferencesView : UserControl
{
  public PreferencesView()
  {
    InitializeComponent();
  }
}