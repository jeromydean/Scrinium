using System.Globalization;
using System.IO.Compression;
using System.Text;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using SkiaSharp;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Writes a single-page PDF that shows one image filling the page, through PDFsharp's object API. The
/// image samples are embedded as given (JPEG bytes stay JPEG; other samples are only zlib-compressed),
/// so the page PDF loses nothing.
/// </summary>
public static class PdfImagePage
{
  private const string ImageName = "/Im0";

  /// <summary>Creates the PDF.</summary>
  /// <param name="image">The image, as stored (before <paramref name="origin"/> is applied).</param>
  /// <param name="pageWidth">The width of the page in points, as the image is shown.</param>
  /// <param name="pageHeight">The height of the page in points, as the image is shown.</param>
  /// <param name="origin">How the stored image is turned to be shown (EXIF orientation); the PDF draws it turned.</param>
  /// <returns>The PDF file's bytes.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="image"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException">A page side is not positive.</exception>
  public static byte[] Create(PdfImage image, double pageWidth, double pageHeight, SKEncodedOrigin origin = SKEncodedOrigin.TopLeft)
  {
    ArgumentNullException.ThrowIfNull(image);
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(pageWidth, 0);
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(pageHeight, 0);

    using (PdfDocument document = new())
    {
      AddImagePage(document, image, pageWidth, pageHeight, origin);
      return Save(document);
    }
  }

  /// <summary>Creates one PDF with a page per entry, each showing its image filling the page, as <see cref="Create"/> does for one.</summary>
  /// <param name="pages">The pages, in order.</param>
  /// <returns>The PDF file's bytes.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="pages"/> or one of its entries is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="pages"/> is empty.</exception>
  /// <exception cref="ArgumentOutOfRangeException">A page side is not positive.</exception>
  public static byte[] CreateDocument(IReadOnlyList<PdfImagePageSpec> pages)
  {
    ArgumentNullException.ThrowIfNull(pages);
    if (pages.Count == 0)
    {
      throw new ArgumentException("A document needs at least one page.", nameof(pages));
    }

    foreach (PdfImagePageSpec page in pages)
    {
      ArgumentNullException.ThrowIfNull(page, nameof(pages));
      ArgumentNullException.ThrowIfNull(page.Image, nameof(pages));
      ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(page.PageWidth, 0, nameof(pages));
      ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(page.PageHeight, 0, nameof(pages));
    }

    using (PdfDocument document = new())
    {
      foreach (PdfImagePageSpec page in pages)
      {
        AddImagePage(document, page.Image, page.PageWidth, page.PageHeight, page.Origin);
      }

      return Save(document);
    }
  }

  /// <summary>Compresses samples with zlib, as <c>/FlateDecode</c> expects.</summary>
  public static byte[] Deflate(ReadOnlySpan<byte> samples)
  {
    using (MemoryStream compressed = new())
    {
      using (ZLibStream zlib = new(compressed, CompressionLevel.Optimal, leaveOpen: true))
      {
        zlib.Write(samples);
      }

      return compressed.ToArray();
    }
  }

  /// <summary>
  /// The <c>cm</c> matrix [a b c d e f] that maps the image's unit square onto the page so the stored
  /// image appears turned by <paramref name="origin"/> (EXIF orientation 1 to 8).
  /// </summary>
  public static IReadOnlyList<double> Placement(double pageWidth, double pageHeight, SKEncodedOrigin origin)
  {
    double w = pageWidth;
    double h = pageHeight;
    return origin switch
    {
      SKEncodedOrigin.TopRight => [-w, 0, 0, h, w, 0],
      SKEncodedOrigin.BottomRight => [-w, 0, 0, -h, w, h],
      SKEncodedOrigin.BottomLeft => [w, 0, 0, -h, 0, h],
      SKEncodedOrigin.LeftTop => [0, -h, -w, 0, w, h],
      SKEncodedOrigin.RightTop => [0, -h, w, 0, 0, h],
      SKEncodedOrigin.RightBottom => [0, h, w, 0, 0, 0],
      SKEncodedOrigin.LeftBottom => [0, h, -w, 0, w, 0],
      _ => [w, 0, 0, h, 0, 0],
    };
  }

  private static void AddImagePage(PdfDocument document, PdfImage image, double pageWidth, double pageHeight, SKEncodedOrigin origin)
  {
    PdfPage page = document.AddPage();
    page.Width = PdfSharp.Drawing.XUnit.FromPoint(pageWidth);
    page.Height = PdfSharp.Drawing.XUnit.FromPoint(pageHeight);

    PdfDictionary xObject = AddImage(document, image);
    PdfDictionary xObjects = new(document);
    xObjects.Elements[ImageName] = xObject.Reference;
    page.Resources.Elements["/XObject"] = xObjects;

    string matrix = string.Join(' ', Placement(pageWidth, pageHeight, origin).Select(Number));
    // The content stream is an object of its own, like the image. (PDFsharp's page.Contents.CreateSingleContent() saved
    // "/Contents []" here, a blank page for every reader that draws only the page content, e.g. Tika's OCR.)
    PdfDictionary content = new(document);
    content.CreateStream(Encoding.ASCII.GetBytes("q " + matrix + " cm " + ImageName + " Do Q"));
    document.Internals.AddObject(content);
    page.Elements["/Contents"] = content.Reference;
  }

  private static byte[] Save(PdfDocument document)
  {
    using (MemoryStream pdf = new())
    {
      document.Save(pdf, closeStream: false);
      return pdf.ToArray();
    }
  }

  private static PdfDictionary AddImage(PdfDocument document, PdfImage image)
  {
    PdfDictionary dictionary = new(document);
    dictionary.Elements.SetName("/Type", "/XObject");
    dictionary.Elements.SetName("/Subtype", "/Image");
    dictionary.Elements.SetInteger("/Width", image.Width);
    dictionary.Elements.SetInteger("/Height", image.Height);
    dictionary.Elements.SetName("/ColorSpace", image.ColorSpace);
    dictionary.Elements.SetInteger("/BitsPerComponent", image.BitsPerComponent);
    dictionary.Elements.SetName("/Filter", image.Filter);
    if (image.Decode is { Count: > 0 } decode)
    {
      PdfArray array = new(document);
      foreach (double value in decode)
      {
        array.Elements.Add(new PdfReal(value));
      }

      dictionary.Elements["/Decode"] = array;
    }

    if (image.SoftMask is { } mask)
    {
      dictionary.Elements["/SMask"] = AddImage(document, mask).Reference;
    }

    dictionary.CreateStream(image.Data);
    document.Internals.AddObject(dictionary);
    return dictionary;
  }

  private static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}