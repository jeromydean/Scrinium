using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Scrinium.Desktop.Concept.Views;

/// <summary>The settings and administration sections.</summary>
public sealed partial class AdminNav : UserControl
{
  private string _active = "Users";

  /// <summary>Creates the navigation.</summary>
  public AdminNav()
  {
    AvaloniaXamlLoader.Load(this);
    Highlight();
  }

  /// <summary>The highlighted section: Preferences, Users or Tags.</summary>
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
    foreach (string name in new[] { "Preferences", "Users", "Tags" })
    {
      if (this.FindControl<Border>(name) is { } item)
      {
        item.Classes.Set("active", name == _active);
      }
    }
  }
}