using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml;
using Scrinium.Desktop.Concept.Controls;

namespace Scrinium.Desktop.Concept.Views;

/// <summary>A document viewer: toolbar, page strip and continuous pages.</summary>
public sealed partial class DocViewer : UserControl
{
  /// <summary>Creates the viewer.</summary>
  public DocViewer() => AvaloniaXamlLoader.Load(this);

  /// <summary>The kind of page shown.</summary>
  public PageKind Kind
  {
    get => Get<MockPage>("MainPage").Kind;
    set
    {
      Get<MockPage>("MainPage").Kind = value;
      Get<MockPage>("NextPage").Kind = value;
    }
  }

  /// <summary>Seeds the shown pages.</summary>
  public int Seed
  {
    get => Get<MockPage>("MainPage").Seed;
    set
    {
      Get<MockPage>("MainPage").Seed = value;
      Get<MockPage>("NextPage").Seed = value + 1;
    }
  }

  /// <summary>The width of a page at the current zoom.</summary>
  public double PageWidth
  {
    get => Get<MockPage>("MainPage").Width;
    set
    {
      foreach (string name in new[] { "MainPage", "NextPage" })
      {
        MockPage page = Get<MockPage>(name);
        page.Width = value;
        page.Height = value * 11 / 8.5;
      }
    }
  }

  /// <summary>The current page and the page count, e.g. ("1", " / 2").</summary>
  public string PageLabel
  {
    get => Get<TextBlock>("PageText").Text ?? string.Empty;
    set
    {
      string[] parts = value.Split('/');
      Get<TextBlock>("PageText").Text = parts[0].Trim();
      Get<TextBlock>("PageCountText").Text = parts.Length > 1 ? " / " + parts[1].Trim() : string.Empty;
    }
  }

  /// <summary>Hides the page strip and the wide toolbar parts, for docked panes.</summary>
  public bool Compact
  {
    get => !Get<Border>("ThumbsPane").IsVisible;
    set
    {
      Get<Border>("ThumbsPane").IsVisible = !value;
      Get<ToggleButton>("ThumbsToggle").IsChecked = !value;
      Get<StackPanel>("FindPanel").IsVisible = !value;
      Get<StackPanel>("CompactPanel").IsVisible = value;
      Get<Button>("FitButton").IsVisible = !value;
      Get<Button>("RotateButton").IsVisible = !value;
    }
  }

  private T Get<T>(string name)
    where T : Control =>
    this.FindControl<T>(name) ?? throw new InvalidOperationException("No control named " + name + ".");
}