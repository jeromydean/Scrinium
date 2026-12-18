using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace Scrinium.Desktop.Viewer;

/// <summary>
/// Turns a thumbnail's image bytes into a <see cref="Bitmap"/>. Bytes that are missing, empty or not
/// an image Avalonia can decode give <c>null</c>, so the view shows its placeholder instead.
/// </summary>
public sealed class PngBytesToBitmapConverter : IValueConverter
{
  /// <summary>The shared instance used by the views.</summary>
  public static PngBytesToBitmapConverter Instance { get; } = new();

  /// <summary>Decodes <paramref name="bytes"/>, or returns <c>null</c> when they are not an image.</summary>
  /// <param name="bytes">The encoded image, e.g. a PNG.</param>
  public static Bitmap? Decode(byte[]? bytes)
  {
    if (bytes is null || bytes.Length == 0)
    {
      return null;
    }

    using (MemoryStream stream = new(bytes, writable: false))
    {
      try
      {
        return new Bitmap(stream);
      }
      catch (ArgumentException)
      {
        // Avalonia throws ArgumentException ("Unable to load bitmap from provided data") for bytes
        // it cannot decode; the placeholder is shown instead.
        return null;
      }
    }
  }

  /// <inheritdoc />
  public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    Decode(value as byte[]);

  /// <inheritdoc />
  public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    throw new NotSupportedException("A bitmap is never turned back into bytes.");
}