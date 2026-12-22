using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Shell;

namespace Scrinium.Desktop.Tests.Views;

public sealed class NamedControlFinderTests
{
  [AvaloniaFact]
  public void Find_NamedChild_ReturnsIt()
  {
    TextBlock title = new() { Name = "Title" };
    StackPanel root = new() { Children = { new Border(), new Border { Child = title } } };

    Assert.Same(title, NamedControlFinder.Find<TextBlock>(root, "Title"));
  }

  [AvaloniaFact]
  public void Find_RootHasTheName_ReturnsTheRoot()
  {
    StackPanel root = new() { Name = "Root" };

    Assert.Same(root, NamedControlFinder.Find<StackPanel>(root, "Root"));
  }

  [AvaloniaFact]
  public void Find_NoControlHasTheName_Throws()
  {
    StackPanel root = new() { Children = { new TextBlock { Name = "Title" } } };

    InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => NamedControlFinder.Find<TextBlock>(root, "Missing"));

    Assert.Equal("No control named Missing.", ex.Message);
  }

  [AvaloniaFact]
  public void Find_TwoControlsHaveTheName_Throws()
  {
    StackPanel root = new() { Children = { new TextBlock { Name = "Title" }, new Border { Child = new TextBlock { Name = "Title" } } } };

    InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => NamedControlFinder.Find<TextBlock>(root, "Title"));

    Assert.Equal("2 controls are named Title; names must be unique.", ex.Message);
  }

  [AvaloniaFact]
  public void Find_ControlOfAnotherType_Throws()
  {
    StackPanel root = new() { Children = { new TextBlock { Name = "Title" } } };

    InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => NamedControlFinder.Find<Button>(root, "Title"));

    Assert.Equal("The control named Title is a TextBlock, not a Button.", ex.Message);
  }

  [AvaloniaFact]
  public void Find_ControlInsideAUserControl_FindsWhatFindControlMisses()
  {
    MainWindow window = new();
    TopBar topBar = window.FindControl<TopBar>("TopBarArea")
      ?? throw new InvalidOperationException("The main window has no top bar.");

    // The search box is in the top bar's own name scope, which the window's FindControl doesn't enter.
    Assert.Null(window.FindControl<TextBox>("SearchBox"));
    Assert.Same(topBar.FindControl<TextBox>("SearchBox"), NamedControlFinder.Find<TextBox>(window, "SearchBox"));
  }

  [AvaloniaFact]
  public void Find_ControlOnlyInTheVisualTree_ReturnsIt()
  {
    TextBlock inside = new() { Name = "Inside" };
    StackPanel root = new() { Children = { new VisualOnlyHost(inside) } };

    Assert.Same(inside, NamedControlFinder.Find<TextBlock>(root, "Inside"));
  }

  [AvaloniaFact]
  public void Find_ControlInBothTrees_IsCountedOnce()
  {
    TextBlock title = new() { Name = "Title" };
    Window window = new() { Content = new Border { Child = title } };
    window.Show();
    try
    {
      Assert.Same(title, NamedControlFinder.Find<TextBlock>(window, "Title"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void Find_NullRootOrBlankName_Throws()
  {
    Assert.Throws<ArgumentNullException>(() => NamedControlFinder.Find<Control>(null!, "Title")); // null! tests the guard.
    Assert.Throws<ArgumentException>(() => NamedControlFinder.Find<Control>(new StackPanel(), " "));
  }

  // A control whose child is only a visual child, like content built inside a template.
  private sealed class VisualOnlyHost : Control
  {
    public VisualOnlyHost(Control child)
    {
      VisualChildren.Add(child);
    }
  }
}