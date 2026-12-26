using Avalonia.Controls;
using Avalonia.Media;
using SkiaSharp;

namespace Scrinium.Desktop.Views.Settings;

/// <summary>The theme's colors for the charts (CHART-1), read from the control's resources so light and dark both work.</summary>
/// <param name="Text">Axis labels and legends.</param>
/// <param name="Grid">Separator lines.</param>
/// <param name="Accent">The first series.</param>
/// <param name="Success">Done.</param>
/// <param name="Warning">Waiting.</param>
/// <param name="Error">Failed.</param>
public sealed record ChartColors(SKColor Text, SKColor Grid, SKColor Accent, SKColor Success, SKColor Warning, SKColor Error)
{
  /// <summary>Reads the colors <paramref name="control"/> sees in its current theme.</summary>
  public static ChartColors Of(Control control)
  {
    ArgumentNullException.ThrowIfNull(control);
    return new ChartColors(
      Read(control, "ScMutedForegroundBrush", SKColors.Gray),
      Read(control, "ScCardBorderBrush", SKColors.LightGray).WithAlpha(160),
      Read(control, "ScAccentBrush", SKColors.SteelBlue),
      Read(control, "ScSuccessBrush", SKColors.SeaGreen),
      Read(control, "ScWarningBrush", SKColors.Orange),
      Read(control, "ScErrorBrush", SKColors.IndianRed));
  }

  /// <summary>Reads one brush's color as <paramref name="control"/> sees it in its current theme.</summary>
  public static SKColor Read(Control control, string key, SKColor fallback)
  {
    ArgumentNullException.ThrowIfNull(control);
    if (!control.TryFindResource(key, control.ActualThemeVariant, out object? value))
    {
      return fallback;
    }

    Color? color = value switch
    {
      ISolidColorBrush brush => brush.Color,
      Color c => c,
      _ => null,
    };
    return color is { } found ? new SKColor(found.R, found.G, found.B, found.A) : fallback;
  }
}