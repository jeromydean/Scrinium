namespace Scrinium.Core.Models;

/// <summary>
/// The four corners of a barcode, named as the code itself reads: on a page scanned upside down, <see cref="TopLeft"/> is
/// at the lower right. Four corners rather than an upright box, so they also fit a tilted code.
/// </summary>
/// <param name="TopLeft">Where the code starts.</param>
/// <param name="TopRight">The next corner in reading direction.</param>
/// <param name="BottomRight">Opposite <paramref name="TopLeft"/>.</param>
/// <param name="BottomLeft">Below <paramref name="TopLeft"/> as the code reads.</param>
public sealed record BarcodeCorners(BarcodePoint TopLeft, BarcodePoint TopRight, BarcodePoint BottomRight, BarcodePoint BottomLeft)
{
  /// <summary>The smallest X of the corners.</summary>
  public double Left => Math.Min(Math.Min(TopLeft.X, TopRight.X), Math.Min(BottomRight.X, BottomLeft.X));

  /// <summary>The largest X of the corners.</summary>
  public double Right => Math.Max(Math.Max(TopLeft.X, TopRight.X), Math.Max(BottomRight.X, BottomLeft.X));

  /// <summary>The smallest Y of the corners.</summary>
  public double Top => Math.Min(Math.Min(TopLeft.Y, TopRight.Y), Math.Min(BottomRight.Y, BottomLeft.Y));

  /// <summary>The largest Y of the corners.</summary>
  public double Bottom => Math.Max(Math.Max(TopLeft.Y, TopRight.Y), Math.Max(BottomRight.Y, BottomLeft.Y));

  /// <summary>The four corners, each changed by <paramref name="change"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="change"/> is null.</exception>
  public BarcodeCorners Map(Func<BarcodePoint, BarcodePoint> change)
  {
    ArgumentNullException.ThrowIfNull(change);
    return new BarcodeCorners(change(TopLeft), change(TopRight), change(BottomRight), change(BottomLeft));
  }

  /// <summary><c>true</c> when every coordinate is from 0 to 1, as fractions of a page are.</summary>
  public bool IsWithinPage() =>
    IsFraction(TopLeft) && IsFraction(TopRight) && IsFraction(BottomRight) && IsFraction(BottomLeft);

  // Not-a-number fails both comparisons.
  private static bool IsFraction(BarcodePoint point) => point.X is >= 0 and <= 1 && point.Y is >= 0 and <= 1;
}