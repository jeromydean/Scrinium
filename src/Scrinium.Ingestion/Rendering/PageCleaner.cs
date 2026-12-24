namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Turns a gray page image into pure black and white for OCR (ING-10): dark corners become white, then a pixel is black
/// when it is clearly darker than its surroundings, or very dark on its own.
/// </summary>
public static class PageCleaner
{
  /// <summary>A corner pixel below this is a dark border (scanner lid, desk, rotation fill), not paper.</summary>
  public const int DarkCorner = 128;

  /// <summary>How far a border pixel may differ from its corner's gray.</summary>
  public const int CornerTolerance = 12;

  /// <summary>A pixel below this is black whatever surrounds it, so a solid title bar stays solid.</summary>
  public const int AlwaysBlack = 64;

  /// <summary>A pixel is black when it is below this share (percent) of the mean around it.</summary>
  public const int LocalPercent = 85;

  /// <summary>The page's shorter side is this many times the side of the square the local mean is taken over.</summary>
  public const int WindowsPerSide = 40;

  /// <summary>The smallest side of that square, in pixels.</summary>
  public const int MinWindow = 32;

  /// <summary>Returns the page in black (0) and white (255).</summary>
  public static GrayImage Clean(GrayImage page)
  {
    ArgumentNullException.ThrowIfNull(page);
    return Binarize(FillDarkCorners(page));
  }

  /// <summary>Paints white what is connected to a dark corner and has its gray; a dark bar that touches no corner stays.</summary>
  public static GrayImage FillDarkCorners(GrayImage page)
  {
    ArgumentNullException.ThrowIfNull(page);
    int width = page.Width;
    int height = page.Height;
    byte[] source = page.Pixels;
    byte[] result = (byte[])source.Clone();
    bool[] seen = new bool[source.Length];
    Stack<int> open = new();
    foreach (int corner in new[] { 0, width - 1, (height - 1) * width, (height * width) - 1 })
    {
      int gray = source[corner];
      if (gray >= DarkCorner)
      {
        continue;
      }

      Visit(corner);
      while (open.TryPop(out int index))
      {
        result[index] = 255;
        int x = index % width;
        if (x > 0)
        {
          Visit(index - 1);
        }

        if (x < width - 1)
        {
          Visit(index + 1);
        }

        if (index >= width)
        {
          Visit(index - width);
        }

        if (index < source.Length - width)
        {
          Visit(index + width);
        }
      }

      void Visit(int index)
      {
        if (!seen[index] && Math.Abs(source[index] - gray) <= CornerTolerance)
        {
          seen[index] = true;
          open.Push(index);
        }
      }
    }

    return new GrayImage(width, height, result);
  }

  /// <summary>Black and white by the local mean, with running column sums, so memory stays at one row.</summary>
  public static GrayImage Binarize(GrayImage page)
  {
    ArgumentNullException.ThrowIfNull(page);
    int width = page.Width;
    int height = page.Height;
    byte[] source = page.Pixels;
    byte[] result = new byte[source.Length];
    int radius = Math.Max(MinWindow, Math.Min(width, height) / WindowsPerSide) / 2;
    int[] columns = new int[width];
    for (int y = 0; y < Math.Min(radius, height); y++)
    {
      AddRow(y, 1);
    }

    for (int y = 0; y < height; y++)
    {
      if (y + radius < height)
      {
        AddRow(y + radius, 1);
      }

      if (y - radius - 1 >= 0)
      {
        AddRow(y - radius - 1, -1);
      }

      int rows = Math.Min(height - 1, y + radius) - Math.Max(0, y - radius) + 1;
      long sum = 0;
      for (int x = 0; x < Math.Min(radius, width); x++)
      {
        sum += columns[x];
      }

      for (int x = 0; x < width; x++)
      {
        if (x + radius < width)
        {
          sum += columns[x + radius];
        }

        if (x - radius - 1 >= 0)
        {
          sum -= columns[x - radius - 1];
        }

        int count = (Math.Min(width - 1, x + radius) - Math.Max(0, x - radius) + 1) * rows;
        int gray = source[(y * width) + x];
        bool black = gray < AlwaysBlack || (long)gray * count * 100 < sum * LocalPercent;
        result[(y * width) + x] = black ? (byte)0 : (byte)255;
      }
    }

    return new GrayImage(width, height, result);

    void AddRow(int y, int sign)
    {
      ReadOnlySpan<byte> row = source.AsSpan(y * width, width);
      for (int x = 0; x < row.Length; x++)
      {
        columns[x] += sign * row[x];
      }
    }
  }
}