using System.Globalization;
using Avalonia.Data.Converters;
using Material.Icons;

namespace Scrinium.Desktop.Views;

/// <summary>Picks the file-type icon shown in a result row from the source file's content type.</summary>
public sealed class ContentTypeIconConverter : IValueConverter
{
  /// <summary>The shared instance used by the views.</summary>
  public static ContentTypeIconConverter Instance { get; } = new();

  /// <summary>
  /// Returns the icon for a content type: a PDF icon for <c>application/pdf</c>, an image icon for
  /// <c>image/*</c>, and a plain document icon for anything else or <c>null</c>.
  /// </summary>
  /// <param name="contentType">The content type, e.g. "application/pdf".</param>
  public static MaterialIconKind For(string? contentType)
  {
    if (string.Equals(contentType, "application/pdf", StringComparison.OrdinalIgnoreCase))
    {
      return MaterialIconKind.FilePdfBox;
    }

    if (contentType is not null && contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
    {
      return MaterialIconKind.FileImageOutline;
    }

    return MaterialIconKind.FileDocumentOutline;
  }

  /// <inheritdoc />
  public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => For(value as string);

  /// <inheritdoc />
  public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    throw new NotSupportedException("A file-type icon can't be turned back into a content type.");
}