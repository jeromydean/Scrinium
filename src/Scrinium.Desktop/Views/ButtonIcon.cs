using Avalonia;
using Avalonia.Controls;
using Material.Icons;

namespace Scrinium.Desktop.Views;

/// <summary>
/// The icon a <c>withIcon</c> button draws in front of its text (see <c>Styles/Controls.axaml</c>).
/// The button's <see cref="ContentControl.Content"/> stays its plain text, so tests and screen readers
/// read the same words as before.
/// </summary>
public sealed class ButtonIcon : AvaloniaObject
{
  /// <summary>The icon shown in front of the button's text.</summary>
  public static readonly AttachedProperty<MaterialIconKind> KindProperty =
    AvaloniaProperty.RegisterAttached<ButtonIcon, Control, MaterialIconKind>("Kind");

  private ButtonIcon()
  {
  }

  /// <summary>Returns the icon shown in front of <paramref name="control"/>'s text.</summary>
  public static MaterialIconKind GetKind(Control control)
  {
    ArgumentNullException.ThrowIfNull(control);
    return control.GetValue(KindProperty);
  }

  /// <summary>Sets the icon shown in front of <paramref name="control"/>'s text.</summary>
  public static void SetKind(Control control, MaterialIconKind value)
  {
    ArgumentNullException.ThrowIfNull(control);
    control.SetValue(KindProperty, value);
  }
}