namespace Scrinium.Ingestion.Rendering;

/// <summary>The size of a page as it is shown, in points (1/72 inch).</summary>
/// <param name="WidthPoints">The width.</param>
/// <param name="HeightPoints">The height.</param>
public readonly record struct PageSize(double WidthPoints, double HeightPoints)
{
  private const double PointsPerMillimeter = 72 / 25.4;

  /// <summary>How many pixels of <paramref name="image"/>, an image of this page, are one millimeter of it.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="image"/> is null.</exception>
  public double PixelsPerMillimeter(GrayImage image)
  {
    ArgumentNullException.ThrowIfNull(image);
    return image.Width / WidthPoints * PointsPerMillimeter;
  }
}