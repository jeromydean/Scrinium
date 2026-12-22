using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Scrinium.Desktop.Concept.Views;

/// <summary>The left navigation rail: one entry per area of the app.</summary>
public sealed partial class NavRail : UserControl
{
  private string _active = "Search";

  /// <summary>Creates the rail.</summary>
  public NavRail()
  {
    AvaloniaXamlLoader.Load(this);
    Highlight();
  }

  /// <summary>The name of the highlighted entry (Home, Search, Workspace, Processing, Admin, …).</summary>
  public string Active
  {
    get => _active;
    set
    {
      _active = value;
      Highlight();
    }
  }

  private void Highlight()
  {
    foreach (string name in new[] { "Home", "Search", "Workspace", "Saved", "Tags", "Inbox", "Processing", "Audit", "Admin" })
    {
      if (this.FindControl<Button>(name) is { } button)
      {
        button.Classes.Set("active", name == _active);
      }
    }
  }
}