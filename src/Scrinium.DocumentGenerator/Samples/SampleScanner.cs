using System.Buffers.Binary;
using System.Runtime.InteropServices;
using BitMiracle.LibTiff.Classic;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// Turns a text PDF into a "scan": every page rendered at about 300 DPI in grayscale, then written as an image-only
/// PDF (grayscale JPEG pages), one grayscale JPEG or PNG (first page), or a multi-page 1-bit CCITT G4 TIFF. None has
/// a text layer, so the processing worker reads every page by OCR. Every image records 300 DPI, so its page comes
/// out A4 again.
/// </summary>
public static class SampleScanner
{
  /// <summary>The scan resolution.</summary>
  public const int Dpi = 300;

  /// <summary>The longer side of a rendered A4 page at <see cref="Dpi"/>, in pixels.</summary>
  public const int LongerSide = 3508;

  /// <summary>The JPEG quality of scans.</summary>
  public const int JpegQuality = 75;

  // 300 DPI in pixels per meter, for PNG's pHYs.
  private const uint PixelsPerMeter = 11811;

  /// <summary>Scans <paramref name="textPdf"/> into <paramref name="format"/>.</summary>
  /// <param name="textPdf">The document as a text PDF.</param>
  /// <param name="format"><see cref="SampleFormat.Pdf"/>, <see cref="SampleFormat.Tiff"/>, <see cref="SampleFormat.Jpeg"/> or <see cref="SampleFormat.Png"/>.</param>
  /// <exception cref="ArgumentException"><paramref name="format"/> is not a scan format.</exception>
  public static byte[] Scan(byte[] textPdf, SampleFormat format)
  {
    ArgumentNullException.ThrowIfNull(textPdf);
    if (format is not (SampleFormat.Pdf or SampleFormat.Tiff or SampleFormat.Jpeg or SampleFormat.Png))
    {
      throw new ArgumentException("Only PDF, TIFF, JPEG and PNG can be scans.", nameof(format));
    }

    List<GrayPage> pages = Render(textPdf);
    return format switch
    {
      SampleFormat.Jpeg => GrayJpeg(pages[0]),
      SampleFormat.Png => GrayPng(pages[0]),
      SampleFormat.Tiff => G4Tiff(pages),
      _ => ImagePdf(pages),
    };
  }

  private static List<GrayPage> Render(byte[] pdf)
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(pdf))
    {
      List<int> indexes = [.. Enumerable.Range(0, renderer.PageCount)];
      List<GrayPage> pages = [];
      foreach ((int _, byte[] jpeg) in renderer.RenderImages(indexes, LongerSide, 92))
      {
        using (SKBitmap color = SKBitmap.Decode(jpeg))
        {
          byte[] gray = new byte[color.Width * color.Height];
          ReadOnlySpan<SKColor> pixels = color.Pixels;
          for (int i = 0; i < gray.Length; i++)
          {
            SKColor pixel = pixels[i];
            gray[i] = (byte)(((pixel.Red * 299) + (pixel.Green * 587) + (pixel.Blue * 114)) / 1000);
          }

          pages.Add(new GrayPage(color.Width, color.Height, gray));
        }
      }

      return pages;
    }
  }

  private static byte[] Encode(GrayPage page, SKEncodedImageFormat format, int quality)
  {
    using (SKBitmap bitmap = new(new SKImageInfo(page.Width, page.Height, SKColorType.Gray8, SKAlphaType.Opaque)))
    {
      IntPtr pixels = bitmap.GetPixels();
      for (int y = 0; y < page.Height; y++)
      {
        Marshal.Copy(page.Samples, y * page.Width, pixels + (y * bitmap.RowBytes), page.Width);
      }

      using (SKData data = bitmap.Encode(format, quality))
      {
        return data.ToArray();
      }
    }
  }

  private static byte[] GrayJpeg(GrayPage page)
  {
    byte[] jpeg = Encode(page, SKEncodedImageFormat.Jpeg, JpegQuality);

    // Set the JFIF density to 300 DPI: SOI, then APP0 "JFIF\0", version (2), units (1), X and Y density (2 each).
    if (jpeg.Length > 18 && jpeg[2] == 0xFF && jpeg[3] == 0xE0 && jpeg.AsSpan(6, 5).SequenceEqual("JFIF\0"u8))
    {
      jpeg[13] = 1;
      BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(14), Dpi);
      BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(16), Dpi);
    }

    return jpeg;
  }

  private static byte[] GrayPng(GrayPage page)
  {
    byte[] png = Encode(page, SKEncodedImageFormat.Png, 100);

    // Insert a pHYs chunk (300 DPI) right after IHDR: the 8-byte signature, then IHDR's 4 + 4 + 13 + 4 bytes.
    const int AfterHeader = 8 + 25;
    byte[] chunk = new byte[4 + 4 + 9 + 4];
    BinaryPrimitives.WriteUInt32BigEndian(chunk, 9);
    "pHYs"u8.CopyTo(chunk.AsSpan(4));
    BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8), PixelsPerMeter);
    BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(12), PixelsPerMeter);
    chunk[16] = 1;
    BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(17), Crc32.Compute(chunk.AsSpan(4, 13)));
    return [.. png.AsSpan(0, AfterHeader), .. chunk, .. png.AsSpan(AfterHeader)];
  }

  private static byte[] ImagePdf(List<GrayPage> pages)
  {
    List<PdfImagePageSpec> specs = [];
    foreach (GrayPage page in pages)
    {
      byte[] jpeg = Encode(page, SKEncodedImageFormat.Jpeg, JpegQuality);
      double width = page.Width * 72.0 / Dpi;
      double height = page.Height * 72.0 / Dpi;
      specs.Add(new PdfImagePageSpec(new PdfImage(page.Width, page.Height, "/DeviceGray", 8, PdfImage.DctDecode, jpeg), width, height));
    }

    return PdfImagePage.CreateDocument(specs);
  }

  private static byte[] G4Tiff(List<GrayPage> pages)
  {
    using (MemoryStream output = new())
    {
      using (Tiff tiff = Tiff.ClientOpen("scan", "w", output, new TiffStream()) ?? throw new InvalidOperationException("LibTiff could not open a TIFF for writing."))
      {
        for (int p = 0; p < pages.Count; p++)
        {
          GrayPage page = pages[p];
          tiff.SetField(TiffTag.SUBFILETYPE, FileType.PAGE);
          tiff.SetField(TiffTag.PAGENUMBER, p, pages.Count);
          tiff.SetField(TiffTag.IMAGEWIDTH, page.Width);
          tiff.SetField(TiffTag.IMAGELENGTH, page.Height);
          tiff.SetField(TiffTag.BITSPERSAMPLE, 1);
          tiff.SetField(TiffTag.SAMPLESPERPIXEL, 1);
          tiff.SetField(TiffTag.COMPRESSION, Compression.CCITTFAX4);
          tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.MINISWHITE);
          tiff.SetField(TiffTag.FILLORDER, FillOrder.MSB2LSB);
          tiff.SetField(TiffTag.ROWSPERSTRIP, page.Height);
          tiff.SetField(TiffTag.XRESOLUTION, (double)Dpi);
          tiff.SetField(TiffTag.YRESOLUTION, (double)Dpi);
          tiff.SetField(TiffTag.RESOLUTIONUNIT, ResUnit.INCH);

          byte[] row = new byte[(page.Width + 7) / 8];
          for (int y = 0; y < page.Height; y++)
          {
            Array.Clear(row);
            for (int x = 0; x < page.Width; x++)
            {
              // MINISWHITE: a set bit is black. Dark pixels (below mid-gray) become black.
              if (page.Samples[(y * page.Width) + x] < 128)
              {
                row[x >> 3] |= (byte)(0x80 >> (x & 7));
              }
            }

            if (!tiff.WriteScanline(row, y))
            {
              throw new InvalidOperationException("LibTiff could not write a scan line.");
            }
          }

          tiff.WriteDirectory();
        }
      }

      return output.ToArray();
    }
  }

  // A rendered page: 8-bit gray samples, row by row.
  private sealed record GrayPage(int Width, int Height, byte[] Samples);
}