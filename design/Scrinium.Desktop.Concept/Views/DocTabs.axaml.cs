using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml;

namespace Scrinium.Desktop.Concept.Views;

/// <summary>The strip of open document tabs with the layout switcher.</summary>
public sealed partial class DocTabs : UserControl
{
  private string _active = "LeaseTab";

  /// <summary>Creates the strip.</summary>
  public DocTabs()
  {
    AvaloniaXamlLoader.Load(this);
    Highlight();
  }

  /// <summary>The name of the active tab: LeaseTab, InvoiceTab or ScanTab.</summary>
  public string Active
  {
    get => _active;
    set
    {
      _active = value;
      Highlight();
    }
  }

  /// <summary>Shows the side-by-side layout as chosen.</summary>
  public bool Split
  {
    get => this.FindControl<ToggleButton>("SplitLayout")?.IsChecked == true;
    set
    {
      if (this.FindControl<ToggleButton>("SplitLayout") is { } split && this.FindControl<ToggleButton>("SingleLayout") is { } single)
      {
        split.IsChecked = value;
        single.IsChecked = !value;
      }
    }
  }

  private void Highlight()
  {
    foreach (string name in new[] { "LeaseTab", "InvoiceTab", "ScanTab" })
    {
      if (this.FindControl<Border>(name) is { } tab)
      {
        tab.Classes.Set("active", name == _active);
      }
    }
  }
}