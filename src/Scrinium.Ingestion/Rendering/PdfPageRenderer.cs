using System.Drawing;
using System.Runtime.Versioning;
using System.Text;
using PdfSharp.Pdf.IO;
using PDFtoImage;
using PDFtoImage.Exceptions;
using Scrinium.Core.Ingestion;
using SkiaSharp;
using PdfiumConversion = PDFtoImage.Conversion;
using PdfSharpDocument = PdfSharp.Pdf.PdfDocument;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Reads a PDF: PDFium (through PDFtoImage) counts and renders the pages, on white, with annotations
/// and form fields, as the page is shown (its <c>/Rotate</c> applied); PDFsharp cuts each page out into
/// a PDF of its own, which stays vector and keeps its text.
/// </summary>
public sealed class PdfPageRenderer : IPageSource
{
  // A PDF ends with %%EOF; a file without one near its end was cut off.
  private const int EndMarkerWindow = 1024;
  private static readonly byte[] EndMarker = Encoding.ASCII.GetBytes("%%EOF");
  private const string UnsupportedPlatformMessage = "PDF rendering runs on Windows, Linux and macOS only.";

  private readonly byte[] _pdf;
  private readonly IReadOnlyList<SizeF> _pageSizes;
  private PdfSharpDocument? _document;

  private PdfPageRenderer(byte[] pdf, IReadOnlyList<SizeF> pageSizes)
  {
    _pdf = pdf;
    _pageSizes = pageSizes;
  }

  /// <inheritdoc />
  public int PageCount => _pageSizes.Count;

  /// <summary>Opens a PDF and checks its page count.</summary>
  /// <param name="pdf">The PDF file's bytes.</param>
  /// <exception cref="IngestionRejectedException">The PDF is damaged, cut off, password-protected, or has no or too many pages.</exception>
  public static PdfPageRenderer Open(byte[] pdf)
  {
    ArgumentNullException.ThrowIfNull(pdf);

    List<SizeF> sizes;
    try
    {
      if (!IsSupportedPlatform)
      {
        throw new PlatformNotSupportedException(UnsupportedPlatformMessage);
      }

      sizes = PdfiumConversion.GetPageSizes(pdf, password: null).ToList();
    }
    catch (PdfPasswordProtectedException ex)
    {
      throw new IngestionRejectedException(RenderLimits.PasswordProtectedMessage, ex);
    }
    catch (PdfUnsupportedSecuritySchemeException ex)
    {
      throw new IngestionRejectedException(RenderLimits.PasswordProtectedMessage, ex);
    }
    catch (PdfException ex)
    {
      throw Unreadable(pdf, ex);
    }

    RenderLimits.CheckPageCount(sizes.Count);
    return new PdfPageRenderer(pdf, sizes);
  }

  /// <inheritdoc />
  public IEnumerable<(int SourceIndex, byte[] Jpeg)> RenderImages(IReadOnlyList<int> sourceIndexes, int longerSide, int jpegQuality)
  {
    ArgumentNullException.ThrowIfNull(sourceIndexes);

    // Pages of one size share their options, so PDFium opens the document once for each run of them.
    foreach (List<(int Index, int Width, int Height)> run in RunsOfEqualSize(sourceIndexes, longerSide))
    {
      RenderOptions options = new(
        Width: run[0].Width,
        Height: run[0].Height,
        WithAnnotations: true,
        WithFormFill: true,
        WithAspectRatio: false,
        BackgroundColor: SKColors.White);

      using (IEnumerator<SKBitmap> bitmaps = RenderRun(run.Select(p => p.Index).ToList(), options).GetEnumerator())
      {
        foreach ((int index, _, _) in run)
        {
          SKBitmap bitmap = Next(bitmaps);
          using (bitmap)
          {
            yield return (index, JpegRendition.Create(bitmap, SKEncodedOrigin.TopLeft, longerSide, jpegQuality));
          }
        }
      }
    }
  }

  /// <summary>Renders a page in gray at the size OCR reads it (<see cref="RenderLimits.OcrSize"/>), as the page is shown (ING-10).</summary>
  /// <param name="sourceIndex">The 0-based page, below <see cref="PageCount"/>.</param>
  /// <exception cref="IngestionRejectedException">PDFium can't render the page.</exception>
  public GrayImage RenderForOcr(int sourceIndex)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sourceIndex, PageCount);

    SizeF size = _pageSizes[sourceIndex];
    (int width, int height) = RenderLimits.OcrSize(Math.Max(size.Width, 1), Math.Max(size.Height, 1));
    RenderOptions options = new(
      Width: width,
      Height: height,
      WithAnnotations: true,
      WithFormFill: true,
      WithAspectRatio: false,
      BackgroundColor: SKColors.White);
    using (IEnumerator<SKBitmap> bitmaps = RenderRun([sourceIndex], options).GetEnumerator())
    using (SKBitmap bitmap = Next(bitmaps))
    {
      return PageStraightener.FromBitmap(bitmap);
    }
  }

  /// <inheritdoc />
  public byte[] CreatePagePdf(int sourceIndex)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sourceIndex, PageCount);

    try
    {
      _document ??= PdfReader.Open(new MemoryStream(_pdf, writable: false), PdfDocumentOpenMode.Import);
      using (PdfSharpDocument page = new())
      {
        page.AddPage(_document.Pages[sourceIndex]);
        using (MemoryStream output = new())
        {
          page.Save(output, closeStream: false);
          return output.ToArray();
        }
      }
    }
    catch (Exception ex) when (ex is not OutOfMemoryException and not IngestionRejectedException)
    {
      // PDFium read the file, but PDFsharp can't cut it up; the same bytes fail the same way next time.
      throw Unreadable(_pdf, ex);
    }
  }

  /// <inheritdoc />
  public void Dispose() => _document?.Dispose();

  /// <summary><c>true</c> when the file has no <c>%%EOF</c> near its end, so it was cut off.</summary>
  public static bool LooksTruncated(ReadOnlySpan<byte> pdf)
  {
    ReadOnlySpan<byte> tail = pdf.Length > EndMarkerWindow ? pdf[^EndMarkerWindow..] : pdf;
    return tail.IndexOf(EndMarker) < 0;
  }

  private static IngestionRejectedException Unreadable(byte[] pdf, Exception cause) =>
    new(LooksTruncated(pdf) ? RenderLimits.TruncatedMessage : RenderLimits.DamagedPdfMessage, cause);

  private IEnumerable<List<(int Index, int Width, int Height)>> RunsOfEqualSize(IReadOnlyList<int> sourceIndexes, int longerSide)
  {
    List<(int Index, int Width, int Height)> run = [];
    foreach (int index in sourceIndexes)
    {
      ArgumentOutOfRangeException.ThrowIfNegative(index);
      ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, PageCount);
      SizeF size = _pageSizes[index];
      (int width, int height) = RenderLimits.Fit(Math.Max(size.Width, 1), Math.Max(size.Height, 1), longerSide);
      if (run.Count > 0 && (run[0].Width != width || run[0].Height != height))
      {
        yield return run;
        run = [];
      }

      run.Add((index, width, height));
    }

    if (run.Count > 0)
    {
      yield return run;
    }
  }

  private IEnumerable<SKBitmap> RenderRun(IReadOnlyList<int> indexes, RenderOptions options)
  {
    IEnumerator<SKBitmap> bitmaps;
    try
    {
      if (!IsSupportedPlatform)
      {
        throw new PlatformNotSupportedException(UnsupportedPlatformMessage);
      }

      bitmaps = PdfiumConversion.ToImages(_pdf, indexes, password: null, options).GetEnumerator();
    }
    catch (PdfException ex)
    {
      throw Unreadable(_pdf, ex);
    }

    using (bitmaps)
    {
      while (true)
      {
        bool more;
        try
        {
          more = bitmaps.MoveNext();
        }
        catch (PdfException ex)
        {
          throw Unreadable(_pdf, ex);
        }

        if (!more)
        {
          yield break;
        }

        yield return bitmaps.Current;
      }
    }
  }

  // PDFium ships for Windows, Linux and macOS (and mobile); the processing worker runs on the first three.
  [SupportedOSPlatformGuard("windows")]
  [SupportedOSPlatformGuard("linux")]
  [SupportedOSPlatformGuard("macos")]
  private static bool IsSupportedPlatform => OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

  private static SKBitmap Next(IEnumerator<SKBitmap> bitmaps) =>
    bitmaps.MoveNext() ? bitmaps.Current : throw new InvalidOperationException("PDFium rendered fewer pages than asked for.");
}