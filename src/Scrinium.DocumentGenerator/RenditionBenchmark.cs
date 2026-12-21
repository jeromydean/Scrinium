using System.Diagnostics;
using System.Globalization;
using System.Text;
using BitMiracle.LibTiff.Classic;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.DocumentGenerator;

/// <summary>
/// The D19 measurement (ING-1): renders each sample as at upload and compares the original's size with
/// the sum of its page PDFs. Samples are generated (synthetic) plus every file in a samples folder.
/// Prints a Markdown table.
/// </summary>
internal static class RenditionBenchmark
{
  /// <summary>The rule from the ING-1 spec: page PDFs more than this many times the original's size need the user's decision.</summary>
  public const double RatioLimit = 3.0;

  /// <summary>Runs the benchmark and writes the table to <paramref name="output"/>.</summary>
  /// <param name="samplesDirectory">A folder of real, non-personal sample files, or <c>null</c>.</param>
  /// <param name="output">Where the table goes.</param>
  public static void Run(string? samplesDirectory, TextWriter output)
  {
    List<(string Name, byte[] Content)> samples =
    [
      ("generated: 50-page text PDF, one embedded font", TextPdf(50)),
      ("generated: 20-page PDF, one large image on every page", RepeatedImagePdf(20)),
      ("generated: 10-frame bilevel TIFF (CCITT G4)", BilevelTiff(10)),
    ];
    if (samplesDirectory is not null)
    {
      foreach (string path in Directory.GetFiles(samplesDirectory).Order(StringComparer.Ordinal))
      {
        samples.Add(("real: " + Path.GetFileName(path), File.ReadAllBytes(path)));
      }
    }

    output.WriteLine("| Sample | Pages | Original | Sum of page PDFs | Ratio | Thumbnails (sum) | Render time per page |");
    output.WriteLine("|---|---:|---:|---:|---:|---:|---:|");
    foreach ((string name, byte[] content) in samples)
    {
      output.WriteLine(Measure(name, content));
    }
  }

  private static string Measure(string name, byte[] content)
  {
    DirectoryInfo work = Directory.CreateTempSubdirectory("scrinium-benchmark-");
    try
    {
      Stopwatch watch = Stopwatch.StartNew();
      RenderManifest manifest;
      try
      {
        manifest = DocumentRenderer.Render(content, RenderRequest.AtUpload, work.FullName);
      }
      catch (IngestionRejectedException ex)
      {
        return Row(name, "-", Kilobytes(content.Length), "rejected: " + ex.Message, "-", "-", "-");
      }

      watch.Stop();
      long pages = manifest.Pages.Sum(p => new FileInfo(Path.Combine(work.FullName, p.Page!)).Length); // At upload every page has a page PDF.
      long thumbnails = manifest.Pages.Sum(p => new FileInfo(Path.Combine(work.FullName, p.Thumbnail!)).Length); // And a thumbnail.
      return Row(
        name,
        manifest.PageCount.ToString(CultureInfo.InvariantCulture),
        Kilobytes(content.Length),
        Kilobytes(pages),
        ((double)pages / content.Length).ToString("0.00", CultureInfo.InvariantCulture) + "×",
        Kilobytes(thumbnails),
        (watch.Elapsed.TotalMilliseconds / Math.Max(1, manifest.PageCount)).ToString("0", CultureInfo.InvariantCulture) + " ms");
    }
    finally
    {
      work.Delete(recursive: true);
    }
  }

  private static string Row(params string[] cells) => "| " + string.Join(" | ", cells) + " |";

  private static string Kilobytes(long bytes) => (bytes / 1024.0).ToString("N0", CultureInfo.InvariantCulture) + " KB";

  // Text set in one TrueType font, which PDFsharp embeds (as a subset) once for the whole document.
  private static byte[] TextPdf(int pageCount)
  {
    GlobalFontSettings.UseWindowsFontsUnderWindows = true;
    using (PdfDocument document = new())
    {
      XFont font = new("Arial", 10);
      for (int page = 1; page <= pageCount; page++)
      {
        PdfPage pdfPage = document.AddPage();
        using (XGraphics graphics = XGraphics.FromPdfPage(pdfPage))
        {
          for (int line = 0; line < 60; line++)
          {
            string text = string.Format(
              CultureInfo.InvariantCulture,
              "Synthetic page {0}, line {1}: the quick brown fox jumps over the lazy dog 0123456789.",
              page,
              line + 1);
            graphics.DrawString(text, font, XBrushes.Black, new XPoint(40, 50 + (line * 12)));
          }
        }
      }

      return Save(document);
    }
  }

  // One photo-like JPEG shared by every page: the original stores it once.
  private static byte[] RepeatedImagePdf(int pageCount)
  {
    byte[] jpeg = GradientJpeg(2000, 2800);
    using (PdfDocument document = new())
    using (XImage image = XImage.FromStream(new MemoryStream(jpeg)))
    {
      for (int page = 0; page < pageCount; page++)
      {
        PdfPage pdfPage = document.AddPage();
        using (XGraphics graphics = XGraphics.FromPdfPage(pdfPage))
        {
          graphics.DrawImage(image, 0, 0, pdfPage.Width.Point, pdfPage.Height.Point);
        }
      }

      return Save(document);
    }
  }

  private static byte[] GradientJpeg(int width, int height)
  {
    using (SKBitmap bitmap = new(width, height))
    using (SKCanvas canvas = new(bitmap))
    using (SKPaint paint = new())
    {
      paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height), [SKColors.SteelBlue, SKColors.Orange, SKColors.SeaGreen], SKShaderTileMode.Clamp);
      canvas.DrawRect(0, 0, width, height, paint);
      using (SKData data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 85))
      {
        return data.ToArray();
      }
    }
  }

  // A4 at 200 dpi, black text-like bars on white, compressed with CCITT G4 as fax and scanner TIFFs are.
  private static byte[] BilevelTiff(int frameCount)
  {
    const int Width = 1654;
    const int Height = 2339;
    MemoryStream stream = new();
    using (Tiff tiff = Tiff.ClientOpen("benchmark", "w", stream, new TiffStream()) ?? throw new InvalidOperationException("LibTiff could not create a TIFF."))
    {
      for (int frame = 0; frame < frameCount; frame++)
      {
        tiff.SetField(TiffTag.IMAGEWIDTH, Width);
        tiff.SetField(TiffTag.IMAGELENGTH, Height);
        tiff.SetField(TiffTag.BITSPERSAMPLE, 1);
        tiff.SetField(TiffTag.SAMPLESPERPIXEL, 1);
        tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.MINISWHITE);
        tiff.SetField(TiffTag.COMPRESSION, Compression.CCITTFAX4);
        tiff.SetField(TiffTag.ROWSPERSTRIP, Height);
        tiff.SetField(TiffTag.XRESOLUTION, 200f);
        tiff.SetField(TiffTag.YRESOLUTION, 200f);
        tiff.SetField(TiffTag.RESOLUTIONUNIT, ResUnit.INCH);
        tiff.SetField(TiffTag.SUBFILETYPE, FileType.PAGE);
        byte[] row = new byte[(Width + 7) / 8];
        for (int y = 0; y < Height; y++)
        {
          Array.Clear(row);
          bool textLine = (y / 20) % 2 == 0 && y > 150 && y < Height - 150;
          if (textLine)
          {
            // Words: runs of black separated by gaps, shifted per line and frame.
            for (int x = 150 + ((y / 40) + frame) % 30; x < Width - 150; x++)
            {
              if ((x / 9) % 7 != 0 && (x / 63 + y / 40) % 5 != 0)
              {
                row[x / 8] |= (byte)(0x80 >> (x % 8));
              }
            }
          }

          tiff.WriteScanline(row, y);
        }

        tiff.WriteDirectory();
      }
    }

    return stream.ToArray();
  }

  private static byte[] Save(PdfDocument document)
  {
    using (MemoryStream output = new())
    {
      document.Save(output, closeStream: false);
      return output.ToArray();
    }
  }

  /// <summary>Formats the run's date line for the report.</summary>
  public static string Header(DateTimeOffset now) =>
    new StringBuilder().Append("Measured ").Append(now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(" on ").Append(Environment.OSVersion.VersionString).ToString();
}