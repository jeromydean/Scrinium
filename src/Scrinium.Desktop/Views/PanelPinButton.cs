using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Material.Icons;
using Material.Icons.Avalonia;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views;

/// <summary>
/// The pin at a side panel's top right (UI-38): pins the panel, so it stays open beside the content, or unpins it. Its
/// icon, tooltip and accessible name follow the panel. It is hidden while the panel can't dock (the narrow search).
/// </summary>
public sealed class PanelPinButton : Button
{
  /// <summary>Defines <see cref="Panel"/>.</summary>
  public static readonly StyledProperty<SidePanelState?> PanelProperty =
    AvaloniaProperty.Register<PanelPinButton, SidePanelState?>(nameof(Panel));

  /// <summary>The tooltip while the panel is not pinned.</summary>
  public const string PinText = "Keep open";

  /// <summary>The tooltip while the panel is pinned.</summary>
  public const string UnpinText = "Close by itself";

  private readonly MaterialIcon _icon = new() { Width = 16, Height = 16 };

  public PanelPinButton()
  {
    Classes.Add("ghost");
    Padding = new Thickness(4);
    Content = _icon;
    Refresh();
  }

  /// <summary>The panel the button pins.</summary>
  public SidePanelState? Panel
  {
    get => GetValue(PanelProperty);
    set => SetValue(PanelProperty, value);
  }

  // Styled as any other button.
  protected override Type StyleKeyOverride => typeof(Button);

  protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
  {
    base.OnPropertyChanged(change);
    if (change.Property != PanelProperty)
    {
      return;
    }

    if (change.OldValue is SidePanelState old)
    {
      old.PropertyChanged -= OnPanelChanged;
    }

    if (Panel is { } panel)
    {
      panel.PropertyChanged += OnPanelChanged;
    }

    Command = Panel?.TogglePinCommand;
    Refresh();
  }

  private void OnPanelChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

  private void Refresh()
  {
    bool pinned = Panel?.IsPinned == true;
    string text = pinned ? UnpinText : PinText;
    _icon.Kind = pinned ? MaterialIconKind.Pin : MaterialIconKind.PinOutline;
    ToolTip.SetTip(this, text);
    AutomationProperties.SetName(this, text);
    IsVisible = Panel?.CanDock != false;
  }
}