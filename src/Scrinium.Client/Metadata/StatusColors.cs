using Scrinium.Client.Api;

namespace Scrinium.Client.Metadata;

/// <summary>The colours of a status label (WORK-1): each category has one. The status's name is always shown with it.</summary>
public static class StatusColors
{
  private static readonly TagSwatch InProgress = Swatch("blue");
  private static readonly TagSwatch Done = Swatch("green");
  private static readonly TagSwatch Canceled = Swatch("red");

  /// <summary>Returns a category's colours; grey for New and for a category this app doesn't know.</summary>
  /// <param name="category">One of <see cref="StatusCategories"/>.</param>
  public static TagSwatch For(string? category) => category switch
  {
    StatusCategories.InProgress => InProgress,
    StatusCategories.Done => Done,
    StatusCategories.Canceled => Canceled,
    _ => TagPalette.Fallback,
  };

  private static TagSwatch Swatch(string name) => TagPalette.All.First(s => s.Name == name);
}