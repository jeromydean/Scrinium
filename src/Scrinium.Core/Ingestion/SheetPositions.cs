namespace Scrinium.Core.Ingestion;

/// <summary>
/// Sparse sheet positions within a bundle. Appending takes the last position plus <see cref="Step"/>,
/// so the gaps leave room to place a sheet between two others later without moving either.
/// </summary>
public static class SheetPositions
{
  /// <summary>The distance between two appended sheets.</summary>
  public const long Step = 1024;

  /// <summary>The position of the first sheet of an empty bundle.</summary>
  public const long First = Step;

  /// <summary>Returns the position after <paramref name="last"/>, the last position in a bundle.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="last"/> is below 1, or there is no room after it.</exception>
  public static long After(long last)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(last, 1);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(last, long.MaxValue - Step);
    return last + Step;
  }

  /// <summary>Returns the position for a new last sheet: <see cref="First"/> for an empty bundle, else after <paramref name="last"/>.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="last"/> is below 1, or there is no room after it.</exception>
  public static long Next(long? last) => last is long value ? After(value) : First;
}