using Avalonia.Controls;
using Avalonia.Input;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// An option of a filter list (SEARCH-23): a check box row or a tag chip. Its data context is an <see cref="IFilterRow"/>. The
/// minus key leaves the option out; its "Leave out" button (<c>Button.leaveOut</c>) shows while the pointer is over it or
/// the keyboard moved the focus to it.
/// </summary>
public abstract class FilterOptionControl : UserControl
{
  /// <summary>The style class of every option.</summary>
  public const string OptionClass = "filterOption";

  private const string KeyboardFocus = ":keyboardfocus";

  /// <summary>Creates the control.</summary>
  protected FilterOptionControl()
  {
    Classes.Add(OptionClass);
  }

  /// <summary>Whether a key press means "leave out": minus on the main keyboard or the number pad, without a modifier.</summary>
  /// <param name="e">The key press.</param>
  /// <exception cref="ArgumentNullException"><paramref name="e"/> is null.</exception>
  public static bool IsMinus(KeyEventArgs e)
  {
    ArgumentNullException.ThrowIfNull(e);
    return (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0
      && (e.KeySymbol == "-" || (string.IsNullOrEmpty(e.KeySymbol) && e.KeyModifiers == KeyModifiers.None && e.Key is Key.OemMinus or Key.Subtract));
  }

  /// <inheritdoc />
  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    if (!e.Handled && IsMinus(e) && DataContext is IFilterRow row)
    {
      row.ToggleExcludedCommand.Execute(null);
      e.Handled = true;
    }
  }

  // Not :focus-within, which a mouse click sets too: the button would then stay over the count.
  /// <inheritdoc />
  protected override void OnGotFocus(FocusChangedEventArgs e)
  {
    base.OnGotFocus(e);
    PseudoClasses.Set(KeyboardFocus, e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional);
  }

  /// <inheritdoc />
  protected override void OnLostFocus(FocusChangedEventArgs e)
  {
    base.OnLostFocus(e);
    PseudoClasses.Set(KeyboardFocus, false);
  }
}