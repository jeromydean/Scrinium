using BitMiracle.LibTiff.Classic;
using Scrinium.Core.Ingestion;
using SkiaSharp;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Reads a TIFF with LibTiff: one page per frame (directory). Each frame is decoded and wrapped in its
/// page PDF without loss. A black-and-white (1-bit) frame stays 1-bit, so a scanned fax page doesn't
/// become a large color image; other frames become 8-bit gray or RGB (with a soft mask when they have
/// transparency). The page size comes from the frame's resolution, which may differ across and down
/// (fax), or <see cref="RenderLimits.DefaultDpi"/>.
/// </summary>
public sealed class TiffPageRenderer : IPageSource
{
  private readonly Tiff _tiff;
  private readonly IReadOnlyList<Frame> _frames;

  private TiffPageRenderer(Tiff tiff, IReadOnlyList<Frame> frames)
  {
    _tiff = tiff;
    _frames = frames;
  }

  /// <inheritdoc />
  public int PageCount => _frames.Count;

  /// <summary>Opens a TIFF and checks its frame count and every frame's size.</summary>
  /// <param name="tiff">The TIFF file's bytes.</param>
  /// <exception cref="IngestionRejectedException">The TIFF is damaged, or has no or too many frames, or a frame that is too large.</exception>
  public static TiffPageRenderer Open(byte[] tiff)
  {
    ArgumentNullException.ThrowIfNull(tiff);
    Tiff.SetErrorHandler(QuietTiffErrorHandler.Instance);

    Tiff? opened = Tiff.ClientOpen("upload", "r", new MemoryStream(tiff, writable: false), new TiffStream())
      ?? throw new IngestionRejectedException(RenderLimits.DamagedTiffMessage);
    try
    {
      int count = opened.NumberOfDirectories();
      RenderLimits.CheckPageCount(count);
      List<Frame> frames = new(count);
      for (short index = 0; index < count; index++)
      {
        if (!opened.SetDirectory(index))
        {
          throw new IngestionRejectedException(RenderLimits.DamagedTiffMessage);
        }

        Frame frame = ReadFrame(opened);
        RenderLimits.CheckFrame(frame.Width, frame.Height);
        frames.Add(frame);
      }

      return new TiffPageRenderer(opened, frames);
    }
    catch
    {
      opened.Dispose();
      throw;
    }
  }

  /// <inheritdoc />
  public IEnumerable<(int SourceIndex, byte[] Jpeg)> RenderImages(IReadOnlyList<int> sourceIndexes, int longerSide, int jpegQuality)
  {
    ArgumentNullException.ThrowIfNull(sourceIndexes);
    foreach (int index in sourceIndexes)
    {
      using (SKBitmap bitmap = DecodeForDisplay(index))
      {
        yield return (index, JpegRendition.Create(bitmap, SKEncodedOrigin.TopLeft, longerSide, jpegQuality));
      }
    }
  }

  /// <inheritdoc />
  public GrayImage RenderForOcr(int sourceIndex)
  {
    using (SKBitmap bitmap = DecodeForDisplay(sourceIndex))
    {
      return GrayRendition.Create(bitmap, SKEncodedOrigin.TopLeft, SizeOf(sourceIndex));
    }
  }

  /// <inheritdoc />
  public PageSize SizeOf(int sourceIndex)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sourceIndex, PageCount);
    Frame frame = _frames[sourceIndex];
    return new PageSize(RenderLimits.ToPoints(frame.Width, frame.DpiX), RenderLimits.ToPoints(frame.Height, frame.DpiY));
  }

  /// <inheritdoc />
  public byte[] CreatePagePdf(int sourceIndex)
  {
    Frame frame = Select(sourceIndex);
    PdfImage image = frame.IsBilevel ? Bilevel(frame) : Color(frame);
    PageSize size = SizeOf(sourceIndex);
    return PdfImagePage.Create(image, size.WidthPoints, size.HeightPoints);
  }

  /// <inheritdoc />
  public void Dispose() => _tiff.Dispose();

  private Frame Select(int sourceIndex)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sourceIndex, PageCount);
    if (!_tiff.SetDirectory((short)sourceIndex))
    {
      throw new IngestionRejectedException(RenderLimits.DamagedTiffMessage);
    }

    return _frames[sourceIndex];
  }

  // 1-bit samples as LibTiff decodes them: rows padded to whole bytes, as PDF expects too.
  private PdfImage Bilevel(Frame frame)
  {
    byte[] rows = ReadBilevelRows(frame);

    // PDF's 1-bit gray has 0 = black; a min-is-white frame has 0 = white, so its samples are read inverted.
    double[]? decode = frame.Photometric == Photometric.MINISWHITE ? [1, 0] : null;
    return new PdfImage(frame.Width, frame.Height, "/DeviceGray", 1, PdfImage.FlateDecode, PdfImagePage.Deflate(rows), decode);
  }

  private byte[] ReadBilevelRows(Frame frame)
  {
    int rowBytes = (frame.Width + 7) / 8;
    int scanline = _tiff.ScanlineSize();
    byte[] buffer = new byte[Math.Max(scanline, rowBytes)];
    byte[] rows = new byte[rowBytes * frame.Height];
    for (int y = 0; y < frame.Height; y++)
    {
      if (!_tiff.ReadScanline(buffer, y))
      {
        throw new IngestionRejectedException(RenderLimits.DamagedTiffMessage);
      }

      Buffer.BlockCopy(buffer, 0, rows, y * rowBytes, rowBytes);
    }

    return rows;
  }

  private PdfImage Color(Frame frame)
  {
    int[] raster = ReadRgba(frame);
    int count = frame.Width * frame.Height;
    bool gray = true;
    bool opaque = true;
    foreach (int pixel in raster)
    {
      gray &= Tiff.GetR(pixel) == Tiff.GetG(pixel) && Tiff.GetG(pixel) == Tiff.GetB(pixel);
      opaque &= Tiff.GetA(pixel) == 255;
    }

    byte[] samples = new byte[count * (gray ? 1 : 3)];
    byte[] alpha = opaque ? [] : new byte[count];
    for (int i = 0; i < count; i++)
    {
      int pixel = raster[i];
      if (gray)
      {
        samples[i] = (byte)Tiff.GetR(pixel);
      }
      else
      {
        samples[i * 3] = (byte)Tiff.GetR(pixel);
        samples[(i * 3) + 1] = (byte)Tiff.GetG(pixel);
        samples[(i * 3) + 2] = (byte)Tiff.GetB(pixel);
      }

      if (!opaque)
      {
        alpha[i] = (byte)Tiff.GetA(pixel);
      }
    }

    PdfImage? mask = opaque ? null : new PdfImage(frame.Width, frame.Height, "/DeviceGray", 8, PdfImage.FlateDecode, PdfImagePage.Deflate(alpha));
    return new PdfImage(frame.Width, frame.Height, gray ? "/DeviceGray" : "/DeviceRGB", 8, PdfImage.FlateDecode, PdfImagePage.Deflate(samples), SoftMask: mask);
  }

  // Every frame as top-left-first RGBA, whatever its layout (strips or tiles, planes, palette, orientation).
  private int[] ReadRgba(Frame frame)
  {
    int[] raster = new int[frame.Width * frame.Height];
    if (!_tiff.ReadRGBAImageOriented(frame.Width, frame.Height, raster, Orientation.TOPLEFT))
    {
      throw new IngestionRejectedException(RenderLimits.DamagedTiffMessage);
    }

    return raster;
  }

  private SKBitmap DecodeForDisplay(int sourceIndex)
  {
    Frame frame = Select(sourceIndex);
    if (frame.IsBilevel)
    {
      byte[] rows = ReadBilevelRows(frame);
      int rowBytes = (frame.Width + 7) / 8;
      byte zero = frame.Photometric == Photometric.MINISWHITE ? (byte)255 : (byte)0;
      byte one = (byte)(255 - zero);
      SKBitmap gray = new(new SKImageInfo(frame.Width, frame.Height, SKColorType.Gray8, SKAlphaType.Opaque));
      Span<byte> pixels = gray.GetPixelSpan();
      for (int y = 0; y < frame.Height; y++)
      {
        Span<byte> row = pixels.Slice(y * gray.RowBytes, frame.Width);
        for (int x = 0; x < frame.Width; x++)
        {
          bool set = (rows[(y * rowBytes) + (x >> 3)] & (0x80 >> (x & 7))) != 0;
          row[x] = set ? one : zero;
        }
      }

      return gray;
    }

    int[] raster = ReadRgba(frame);
    SKBitmap color = new(new SKImageInfo(frame.Width, frame.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
    Span<byte> target = color.GetPixelSpan();
    for (int y = 0; y < frame.Height; y++)
    {
      Span<byte> row = target.Slice(y * color.RowBytes, frame.Width * 4);
      for (int x = 0; x < frame.Width; x++)
      {
        int pixel = raster[(y * frame.Width) + x];
        row[x * 4] = (byte)Tiff.GetR(pixel);
        row[(x * 4) + 1] = (byte)Tiff.GetG(pixel);
        row[(x * 4) + 2] = (byte)Tiff.GetB(pixel);
        row[(x * 4) + 3] = (byte)Tiff.GetA(pixel);
      }
    }

    return color;
  }

  private static Frame ReadFrame(Tiff tiff)
  {
    int width = Int(tiff, TiffTag.IMAGEWIDTH) ?? 0;
    int height = Int(tiff, TiffTag.IMAGELENGTH) ?? 0;
    int bits = Int(tiff, TiffTag.BITSPERSAMPLE) ?? 1;
    int samples = Int(tiff, TiffTag.SAMPLESPERPIXEL) ?? 1;
    Photometric photometric = (Photometric)(Int(tiff, TiffTag.PHOTOMETRIC) ?? (int)Photometric.MINISWHITE);
    bool bilevel = bits == 1 && samples == 1 && !tiff.IsTiled() && photometric is Photometric.MINISWHITE or Photometric.MINISBLACK;

    double? dpiX = Resolution(tiff, TiffTag.XRESOLUTION);
    double? dpiY = Resolution(tiff, TiffTag.YRESOLUTION);
    if (dpiX is null || dpiY is null)
    {
      // One side alone isn't trusted; both fall back to the default.
      dpiX = null;
      dpiY = null;
    }

    return new Frame(width, height, bilevel, photometric, dpiX, dpiY);
  }

  private static int? Int(Tiff tiff, TiffTag tag)
  {
    FieldValue[]? value = tiff.GetField(tag);
    return value is { Length: > 0 } ? value[0].ToInt() : null;
  }

  // Resolution in dots per inch; unit 1 (none) means the values only give the aspect ratio.
  private static double? Resolution(Tiff tiff, TiffTag tag)
  {
    FieldValue[]? value = tiff.GetField(tag);
    if (value is not { Length: > 0 })
    {
      return null;
    }

    double resolution = value[0].ToDouble();
    int unit = Int(tiff, TiffTag.RESOLUTIONUNIT) ?? (int)ResUnit.INCH;
    return unit switch
    {
      (int)ResUnit.INCH when resolution > 0 => resolution,
      (int)ResUnit.CENTIMETER when resolution > 0 => resolution * 2.54,
      _ => null,
    };
  }

  private sealed record Frame(int Width, int Height, bool IsBilevel, Photometric Photometric, double? DpiX, double? DpiY);
}