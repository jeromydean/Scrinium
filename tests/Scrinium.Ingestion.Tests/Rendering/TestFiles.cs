using System.Globalization;
using BitMiracle.LibTiff.Classic;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Ingestion.Tests.Rendering;

/// <summary>Builds synthetic input files for the renderer tests: no real documents or data.</summary>
internal static class TestFiles
{
  /// <summary>A synthetic PDF with <paramref name="pageCount"/> A4 pages.</summary>
  public static byte[] Pdf(int pageCount) =>
    SyntheticPdf.CreateDocument(Enumerable.Range(1, pageCount)
      .Select(i => (IReadOnlyList<string>)["Synthetic page " + i.ToString(CultureInfo.InvariantCulture)])
      .ToList());

  /// <summary>A synthetic PDF whose pages are all turned by <paramref name="degrees"/>.</summary>
  public static byte[] RotatedPdf(int degrees)
  {
    using (PdfDocument document = PdfReader.Open(new MemoryStream(Pdf(1)), PdfDocumentOpenMode.Modify))
    {
      document.Pages[0].Rotate = degrees;
      return Save(document);
    }
  }

  /// <summary>A synthetic PDF that needs <paramref name="password"/> to open.</summary>
  public static byte[] PasswordProtectedPdf(string password)
  {
    using (PdfDocument document = PdfReader.Open(new MemoryStream(Pdf(1)), PdfDocumentOpenMode.Modify))
    {
      document.SecuritySettings.UserPassword = password;
      document.SecuritySettings.OwnerPassword = password + "-owner";
      return Save(document);
    }
  }

  /// <summary>Opens a page PDF the renderer wrote.</summary>
  public static PdfDocument OpenPdf(byte[] pdf) => PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);

  /// <summary>The image XObject of the first page of a page PDF the renderer wrote.</summary>
  public static PdfDictionary FirstImage(PdfDocument document)
  {
    PdfDictionary resources = document.Pages[0].Elements.GetDictionary("/Resources") ?? throw new InvalidOperationException("No resources.");
    PdfDictionary xObjects = resources.Elements.GetDictionary("/XObject") ?? throw new InvalidOperationException("No XObjects.");
    string name = xObjects.Elements.Keys.Single();
    return xObjects.Elements.GetDictionary(name) ?? throw new InvalidOperationException("No image.");
  }

  /// <summary>A bitmap filled with one color.</summary>
  public static SKBitmap Bitmap(int width, int height, SKColor color, SKColorType colorType = SKColorType.Rgba8888)
  {
    SKBitmap bitmap = new(new SKImageInfo(width, height, colorType, SKAlphaType.Unpremul));
    bitmap.Erase(color);
    return bitmap;
  }

  /// <summary>An image with a red left half and a blue right half, so orientation can be checked.</summary>
  public static SKBitmap TwoColorBitmap(int width, int height)
  {
    SKBitmap bitmap = Bitmap(width, height, SKColors.Blue);
    using (SKCanvas canvas = new(bitmap))
    using (SKPaint red = new() { Color = SKColors.Red })
    {
      canvas.DrawRect(0, 0, width / 2f, height, red);
    }

    return bitmap;
  }

  /// <summary>Encodes a bitmap as JPEG or PNG.</summary>
  public static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format, int quality = 90)
  {
    using (SKData data = bitmap.Encode(format, quality))
    {
      return data.ToArray();
    }
  }

  /// <summary>A JPEG of one color.</summary>
  public static byte[] Jpeg(int width, int height, SKColor color)
  {
    using (SKBitmap bitmap = Bitmap(width, height, color))
    {
      return Encode(bitmap, SKEncodedImageFormat.Jpeg);
    }
  }

  /// <summary>A JPEG that says, in its EXIF data, that it must be turned a quarter turn clockwise to be upright.</summary>
  public static byte[] TurnedJpeg(byte[] jpeg)
  {
    // APP1 right after the start marker: "Exif", then a little-endian TIFF directory with only Orientation (0x0112) = 6.
    byte[] exif =
    [
      0xFF, 0xE1, 0x00, 0x22, .. "Exif\0\0"u8, .. "II*\0"u8, 8, 0, 0, 0,
      1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0, 0,
    ];
    return [.. jpeg[..2], .. exif, .. jpeg[2..]];
  }

  /// <summary>A PNG of one color.</summary>
  public static byte[] Png(int width, int height, SKColor color)
  {
    using (SKBitmap bitmap = Bitmap(width, height, color))
    {
      return Encode(bitmap, SKEncodedImageFormat.Png);
    }
  }

  /// <summary>The frames of a TIFF: either 1-bit black-and-white or 8-bit RGB.</summary>
  public sealed record TiffFrame(int Width, int Height, bool Bilevel, float Dpi = 200, SKColor? Color = null, float? DpiY = null);

  /// <summary>A TIFF with the given frames: 1-bit frames are black with a white left half, RGB frames one color.</summary>
  public static byte[] Tiff(params TiffFrame[] frames)
  {
    MemoryStream stream = new();
    using (Tiff tiff = BitMiracle.LibTiff.Classic.Tiff.ClientOpen("test", "w", stream, new TiffStream())
      ?? throw new InvalidOperationException("LibTiff could not create a TIFF."))
    {
      foreach (TiffFrame frame in frames)
      {
        tiff.SetField(TiffTag.IMAGEWIDTH, frame.Width);
        tiff.SetField(TiffTag.IMAGELENGTH, frame.Height);
        tiff.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
        tiff.SetField(TiffTag.ROWSPERSTRIP, frame.Height);
        tiff.SetField(TiffTag.XRESOLUTION, frame.Dpi);
        tiff.SetField(TiffTag.YRESOLUTION, frame.DpiY ?? frame.Dpi);
        tiff.SetField(TiffTag.RESOLUTIONUNIT, ResUnit.INCH);
        tiff.SetField(TiffTag.SUBFILETYPE, FileType.PAGE);
        if (frame.Bilevel)
        {
          tiff.SetField(TiffTag.BITSPERSAMPLE, 1);
          tiff.SetField(TiffTag.SAMPLESPERPIXEL, 1);
          tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.MINISWHITE);
          tiff.SetField(TiffTag.COMPRESSION, Compression.CCITTFAX4);
          int stride = (frame.Width + 7) / 8;
          byte[] row = new byte[stride];
          for (int x = frame.Width / 2; x < frame.Width; x++)
          {
            // MinIsWhite: a 1 bit is black, so the right half is black.
            row[x / 8] |= (byte)(0x80 >> (x % 8));
          }

          for (int y = 0; y < frame.Height; y++)
          {
            tiff.WriteScanline(row, y);
          }
        }
        else
        {
          SKColor color = frame.Color ?? SKColors.Green;
          tiff.SetField(TiffTag.BITSPERSAMPLE, 8);
          tiff.SetField(TiffTag.SAMPLESPERPIXEL, 3);
          tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.RGB);
          tiff.SetField(TiffTag.COMPRESSION, Compression.LZW);
          byte[] row = new byte[frame.Width * 3];
          for (int x = 0; x < frame.Width; x++)
          {
            row[x * 3] = color.Red;
            row[(x * 3) + 1] = color.Green;
            row[(x * 3) + 2] = color.Blue;
          }

          for (int y = 0; y < frame.Height; y++)
          {
            tiff.WriteScanline(row, y);
          }
        }

        tiff.WriteDirectory();
      }
    }

    return stream.ToArray();
  }

  /// <summary>Decodes a rendered JPEG.</summary>
  public static SKBitmap Decode(byte[] image) =>
    SKBitmap.Decode(image) ?? throw new InvalidOperationException("The image could not be decoded.");

  /// <summary><c>true</c> when each channel of <paramref name="actual"/> is within <paramref name="tolerance"/> of <paramref name="expected"/>.</summary>
  public static bool IsNear(SKColor actual, SKColor expected, int tolerance = 24) =>
    Math.Abs(actual.Red - expected.Red) <= tolerance
    && Math.Abs(actual.Green - expected.Green) <= tolerance
    && Math.Abs(actual.Blue - expected.Blue) <= tolerance;

  /// <summary>Finds <paramref name="needle"/> in <paramref name="haystack"/>.</summary>
  public static bool Contains(byte[] haystack, byte[] needle) => haystack.AsSpan().IndexOf(needle) >= 0;

  private static byte[] Save(PdfDocument document)
  {
    using (MemoryStream output = new())
    {
      document.Save(output, closeStream: false);
      return output.ToArray();
    }
  }
}