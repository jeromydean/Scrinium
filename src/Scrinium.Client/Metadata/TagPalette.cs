using System.Globalization;

namespace Scrinium.Client.Metadata;

/// <summary>
/// The twelve tag colours (POC-5) with their chip and text colours in both themes. The names match the API's
/// <c>TagColor</c>; each text colour meets WCAG AA (4.5:1) on its chip.
/// </summary>
public static class TagPalette
{
  /// <summary>The swatch used for a colour name the client doesn't know.</summary>
  public static readonly TagSwatch Fallback = new("slate", "#F1F5F9", "#1E293B", "#334155", "#F1F5F9");

  /// <summary>Every swatch, in the palette's order.</summary>
  public static IReadOnlyList<TagSwatch> All { get; } =
  [
    new("blue", "#DBEAFE", "#1E40AF", "#1E3A8A", "#BFDBFE"),
    new("indigo", "#E0E7FF", "#3730A3", "#312E81", "#C7D2FE"),
    new("purple", "#F3E8FF", "#6B21A8", "#581C87", "#E9D5FF"),
    new("pink", "#FCE7F3", "#9D174D", "#831843", "#FBCFE8"),
    new("red", "#FEE2E2", "#991B1B", "#7F1D1D", "#FECACA"),
    new("orange", "#FFEDD5", "#9A3412", "#7C2D12", "#FED7AA"),
    new("amber", "#FEF3C7", "#92400E", "#78350F", "#FDE68A"),
    new("lime", "#ECFCCB", "#3F6212", "#365314", "#D9F99D"),
    new("green", "#DCFCE7", "#166534", "#14532D", "#BBF7D0"),
    new("teal", "#CCFBF1", "#115E59", "#134E4A", "#99F6E4"),
    new("cyan", "#CFFAFE", "#155E75", "#164E63", "#A5F3FC"),
    Fallback,
  ];

  /// <summary>Returns the swatch named <paramref name="name"/> (case ignored), or <see cref="Fallback"/>.</summary>
  public static TagSwatch Find(string? name) =>
    All.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Fallback;

  /// <summary>Returns the WCAG contrast ratio of two <c>#RRGGBB</c> colours (1 to 21).</summary>
  /// <exception cref="FormatException">A colour isn't <c>#RRGGBB</c>.</exception>
  public static double ContrastRatio(string first, string second)
  {
    double a = RelativeLuminance(first);
    double b = RelativeLuminance(second);
    return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
  }

  private static double RelativeLuminance(string color)
  {
    ArgumentNullException.ThrowIfNull(color);
    if (color.Length != 7 || color[0] != '#' || !int.TryParse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
    {
      throw new FormatException("Expected a colour as #RRGGBB: " + color);
    }

    return (0.2126 * Channel(rgb >> 16)) + (0.7152 * Channel(rgb >> 8)) + (0.0722 * Channel(rgb));
  }

  private static double Channel(int value)
  {
    double c = (value & 0xFF) / 255.0;
    return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
  }
}