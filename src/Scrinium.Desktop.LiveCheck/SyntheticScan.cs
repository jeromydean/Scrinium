using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>
/// A synthetic "scan" for the OCR live check (ING-3): a PNG picture of a page whose words exist only as pixels, so a
/// search can find them only through OCR. Synthetic text only.
/// </summary>
public static class SyntheticScan
{
  /// <summary>The picture's width: an A4 page at 200 DPI.</summary>
  public const int Width = 1654;

  /// <summary>The picture's height: an A4 page at 200 DPI.</summary>
  public const int Height = 2339;

  /// <summary>The resolution the PNG records (<c>pHYs</c>), as a scanner does, so the page PDF Split makes of it is A4.</summary>
  public const int Dpi = 200;

  /// <summary>How far <see cref="TiltedPng"/> is turned, in degrees.</summary>
  public const float TiltDegrees = 20;

  // PNG signature (8 bytes) then IHDR: length (4), type (4), 13 bytes of data, CRC (4).
  private const int AfterHeader = 8 + 4 + 4 + 13 + 4;

  // Letters Tesseract can't mistake for digits or for each other in a clean sans-serif font (no i, j, l, o, q, z).
  private const string Letters = "abcdefghkmnprstu";

  private const int WordLetters = 10;
  private const float FontSize = 48;
  private const float LineHeight = 80;

  /// <summary>
  /// The word the scan of a run holds: <c>scanword</c> and letters spelled from the run id's first hex digits, so it is one
  /// token of its own, unique per run, with no digits OCR could misread. Neither the file name nor any other upload has it.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="runId"/> is blank, shorter than 10 characters or not hexadecimal.</exception>
  public static string WordFor(string runId)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(runId);
    if (runId.Length < WordLetters)
    {
      throw new ArgumentException($"The run id needs at least {WordLetters} hex digits.", nameof(runId));
    }

    StringBuilder word = new("scanword");
    foreach (char c in runId.AsSpan(0, WordLetters))
    {
      if (!char.IsAsciiHexDigit(c))
      {
        throw new ArgumentException("The run id must be hexadecimal.", nameof(runId));
      }

      word.Append(Letters[int.Parse(c.ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture)]);
    }

    return word.ToString();
  }

  /// <summary>
  /// The file name for a run's scan. The hyphen after the run id matters: the index's standard tokenizer keeps <c>&lt;id&gt;.png</c> as
  /// one word, so the id would not be found on its own.
  /// </summary>
  public static string FileNameFor(string runId) =>
    string.Format(CultureInfo.InvariantCulture, "scrinium-live-{0}-scan.png", runId);

  /// <summary>The lines drawn on the scan of a run.</summary>
  public static IReadOnlyList<string> LinesFor(string runId) =>
  [
    "Scrinium UI live check",
    "A synthetic scanned page",
    "The word " + WordFor(runId) + " is only in this picture",
  ];

  /// <summary>
  /// The scan of a run as a PNG of <see cref="Width"/> × <see cref="Height"/> pixels at <see cref="Dpi"/>: black lines on
  /// white. The recorded resolution makes Split's page PDF A4, as for a real scanner's file.
  /// </summary>
  public static byte[] Png(string runId)
  {
    IReadOnlyList<string> lines = LinesFor(runId);
    using (SKBitmap bitmap = new(Width, Height))
    {
      using (SKCanvas canvas = new(bitmap))
      using (SKFont font = new(SKTypeface.Default, FontSize))
      using (SKPaint paint = new() { Color = SKColors.Black, IsAntialias = true })
      {
        canvas.Clear(SKColors.White);
        float y = 240;
        foreach (string line in lines)
        {
          canvas.DrawText(line, 160, y, font, paint);
          y += LineHeight;
        }
      }

      using (SKImage image = SKImage.FromBitmap(bitmap))
      using (SKData data = image.Encode(SKEncodedImageFormat.Png, 100))
      {
        return WithResolution(data.ToArray(), Dpi);
      }
    }
  }

  /// <summary>
  /// The same scan laid crooked on a dark lid (ING-10): the sheet is a little smaller and turned counter-clockwise by
  /// <see cref="TiltDegrees"/>, far more than Tesseract can read without straightening.
  /// </summary>
  public static byte[] TiltedPng(string runId)
  {
    using (SKBitmap sheet = SKBitmap.Decode(Png(runId)))
    using (SKImage picture = SKImage.FromBitmap(sheet))
    using (SKBitmap bitmap = new(Width, Height))
    {
      using (SKCanvas canvas = new(bitmap))
      {
        canvas.Clear(new SKColor(1, 38, 82));
        canvas.Translate(Width / 2f, Height / 2f);
        canvas.RotateDegrees(-TiltDegrees);
        canvas.Scale(0.8f);
        canvas.Translate(-Width / 2f, -Height / 2f);
        canvas.DrawImage(picture, 0, 0, new SKSamplingOptions(SKCubicResampler.Mitchell));
      }

      using (SKImage image = SKImage.FromBitmap(bitmap))
      using (SKData data = image.Encode(SKEncodedImageFormat.Png, 100))
      {
        return WithResolution(data.ToArray(), Dpi);
      }
    }
  }

  /// <summary>Returns <paramref name="png"/> with a <c>pHYs</c> chunk of <paramref name="dpi"/> right after its header.</summary>
  /// <exception cref="ArgumentException"><paramref name="png"/> doesn't start with a PNG signature and header.</exception>
  public static byte[] WithResolution(byte[] png, int dpi)
  {
    ArgumentNullException.ThrowIfNull(png);
    ArgumentOutOfRangeException.ThrowIfLessThan(dpi, 1);
    if (png.Length < AfterHeader || png[0] != 0x89 || !png.AsSpan(12, 4).SequenceEqual("IHDR"u8))
    {
      throw new ArgumentException("Not a PNG with a header.", nameof(png));
    }

    uint pixelsPerMeter = (uint)Math.Round(dpi / 0.0254);
    byte[] chunk = new byte[4 + 4 + 9 + 4];
    BinaryPrimitives.WriteInt32BigEndian(chunk, 9);
    "pHYs"u8.CopyTo(chunk.AsSpan(4));
    BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8), pixelsPerMeter);
    BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(12), pixelsPerMeter);
    chunk[16] = 1; // the unit is the meter
    BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(17), Crc32.Compute(chunk.AsSpan(4, 13)));

    return [.. png.AsSpan(0, AfterHeader), .. chunk, .. png.AsSpan(AfterHeader)];
  }
}