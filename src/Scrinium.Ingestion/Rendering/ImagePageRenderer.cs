using Scrinium.Core.Ingestion;
using SkiaSharp;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Reads a JPEG or PNG image: one page. The page PDF embeds a JPEG's bytes as they are (no re-encoding)
/// and a PNG's pixels zlib-compressed (lossless, with its transparency kept as a soft mask). The page
/// size comes from the image's resolution, or <see cref="RenderLimits.DefaultDpi"/>. EXIF orientation is
/// applied to the thumbnail and the page.
/// </summary>
public sealed class ImagePageRenderer : IPageSource
{
  private readonly byte[] _bytes;
  private readonly SKEncodedImageFormat _format;
  private readonly SKImageInfo _info;
  private readonly SKEncodedOrigin _origin;

  private ImagePageRenderer(byte[] bytes, SKEncodedImageFormat format, SKImageInfo info, SKEncodedOrigin origin)
  {
    _bytes = bytes;
    _format = format;
    _info = info;
    _origin = origin;
  }

  /// <inheritdoc />
  public int PageCount => 1;

  /// <summary>Opens a JPEG or PNG and checks its size.</summary>
  /// <param name="image">The image file's bytes.</param>
  /// <exception cref="IngestionRejectedException">The image is damaged, cut off, too large, or neither JPEG nor PNG.</exception>
  public static ImagePageRenderer Open(byte[] image)
  {
    ArgumentNullException.ThrowIfNull(image);

    using (SKCodec codec = CreateCodec(image))
    {
      if (codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png))
      {
        throw new IngestionRejectedException(RenderLimits.UnknownFormatMessage);
      }

      RenderLimits.CheckFrame(codec.Info.Width, codec.Info.Height);
      return new ImagePageRenderer(image, codec.EncodedFormat, codec.Info, codec.EncodedOrigin);
    }
  }

  /// <inheritdoc />
  public IEnumerable<(int SourceIndex, byte[] Jpeg)> RenderImages(IReadOnlyList<int> sourceIndexes, int longerSide, int jpegQuality)
  {
    ArgumentNullException.ThrowIfNull(sourceIndexes);
    foreach (int index in sourceIndexes)
    {
      ArgumentOutOfRangeException.ThrowIfNotEqual(index, 0);
      using (SKBitmap bitmap = Decode(longerSide))
      {
        yield return (index, JpegRendition.Create(bitmap, _origin, longerSide, jpegQuality));
      }
    }
  }

  /// <inheritdoc />
  public GrayImage RenderForOcr(int sourceIndex)
  {
    PageSize size = SizeOf(sourceIndex);
    using (SKBitmap bitmap = Decode(longerSide: null))
    {
      return GrayRendition.Create(bitmap, _origin, size);
    }
  }

  /// <inheritdoc />
  public PageSize SizeOf(int sourceIndex)
  {
    ArgumentOutOfRangeException.ThrowIfNotEqual(sourceIndex, 0);
    return SizeOf(ReadHeader());
  }

  /// <inheritdoc />
  public byte[] CreatePagePdf(int sourceIndex)
  {
    ArgumentOutOfRangeException.ThrowIfNotEqual(sourceIndex, 0);

    ImageHeader header = ReadHeader();

    // Decode the whole image once even for a JPEG: a cut-off file is rejected here, not shown half grey.
    PdfImage image;
    if (_format == SKEncodedImageFormat.Jpeg && header.Precision == 8 && header.Components is 1 or 3 or 4)
    {
      using (Decode(longerSide: null))
      {
        image = JpegAsItIs(header);
      }
    }
    else
    {
      image = Lossless();
    }

    PageSize size = SizeOf(header);
    return PdfImagePage.Create(image, size.WidthPoints, size.HeightPoints, _origin);
  }

  /// <inheritdoc />
  public void Dispose()
  {
  }

  private ImageHeader ReadHeader() => _format == SKEncodedImageFormat.Jpeg
    ? ImageHeader.ReadJpeg(_bytes) ?? throw new IngestionRejectedException(RenderLimits.DamagedImageMessage)
    : ImageHeader.ReadPng(_bytes);

  private PageSize SizeOf(ImageHeader header)
  {
    bool swapped = _origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
    double width = RenderLimits.ToPoints(_info.Width, header.DpiX);
    double height = RenderLimits.ToPoints(_info.Height, header.DpiY);
    return swapped ? new PageSize(height, width) : new PageSize(width, height);
  }

  private PdfImage JpegAsItIs(ImageHeader header)
  {
    (string ColorSpace, double[]? Decode) space = header.Components switch
    {
      1 => ("/DeviceGray", null),
      3 => ("/DeviceRGB", null),
      // Adobe writes CMYK JPEGs inverted; the /Decode array turns them back.
      _ => ("/DeviceCMYK", header.HasAdobeMarker ? [1, 0, 1, 0, 1, 0, 1, 0] : null),
    };
    return new PdfImage(_info.Width, _info.Height, space.ColorSpace, 8, PdfImage.DctDecode, _bytes, space.Decode);
  }

  // Gray stays gray; anything else becomes 8-bit RGB, with the alpha channel as a soft mask when any pixel isn't opaque.
  private PdfImage Lossless()
  {
    bool gray = _info.ColorType == SKColorType.Gray8;
    using (SKBitmap bitmap = Decode(longerSide: null, gray ? SKColorType.Gray8 : SKColorType.Rgba8888))
    {
      ReadOnlySpan<byte> pixels = bitmap.GetPixelSpan();
      int count = _info.Width * _info.Height;
      if (gray)
      {
        return new PdfImage(_info.Width, _info.Height, "/DeviceGray", 8, PdfImage.FlateDecode, PdfImagePage.Deflate(Packed(pixels, bitmap.RowBytes, _info.Width, _info.Height)));
      }

      byte[] rgb = new byte[count * 3];
      byte[] alpha = new byte[count];
      bool opaque = true;
      for (int y = 0; y < _info.Height; y++)
      {
        ReadOnlySpan<byte> row = pixels.Slice(y * bitmap.RowBytes, _info.Width * 4);
        for (int x = 0; x < _info.Width; x++)
        {
          int pixel = (y * _info.Width) + x;
          rgb[pixel * 3] = row[x * 4];
          rgb[(pixel * 3) + 1] = row[(x * 4) + 1];
          rgb[(pixel * 3) + 2] = row[(x * 4) + 2];
          alpha[pixel] = row[(x * 4) + 3];
          opaque &= alpha[pixel] == 255;
        }
      }

      PdfImage? mask = opaque ? null : new PdfImage(_info.Width, _info.Height, "/DeviceGray", 8, PdfImage.FlateDecode, PdfImagePage.Deflate(alpha));
      return new PdfImage(_info.Width, _info.Height, "/DeviceRGB", 8, PdfImage.FlateDecode, PdfImagePage.Deflate(rgb), SoftMask: mask);
    }
  }

  private static byte[] Packed(ReadOnlySpan<byte> pixels, int rowBytes, int rowLength, int rows)
  {
    byte[] packed = new byte[rowLength * rows];
    for (int y = 0; y < rows; y++)
    {
      pixels.Slice(y * rowBytes, rowLength).CopyTo(packed.AsSpan(y * rowLength));
    }

    return packed;
  }

  // Decodes at full size, or (JPEG only) at the smallest scale the decoder offers that is still at
  // least longerSide on the longer side, which is much faster for a thumbnail of a large photo.
  private SKBitmap Decode(int? longerSide, SKColorType colorType = SKColorType.Rgba8888)
  {
    using (SKCodec codec = CreateCodec(_bytes))
    {
      SKSizeI size = new(_info.Width, _info.Height);
      if (longerSide is int side && _format == SKEncodedImageFormat.Jpeg)
      {
        float scale = Math.Min(1f, (float)side / Math.Max(_info.Width, _info.Height));
        SKSizeI scaled = codec.GetScaledDimensions(scale);
        if (Math.Max(scaled.Width, scaled.Height) >= side)
        {
          size = scaled;
        }
      }

      SKImageInfo target = new(size.Width, size.Height, colorType, colorType == SKColorType.Gray8 ? SKAlphaType.Opaque : SKAlphaType.Unpremul);
      SKBitmap bitmap = new(target);
      SKCodecResult result = codec.GetPixels(target, bitmap.GetPixels());
      if (result == SKCodecResult.Success)
      {
        return bitmap;
      }

      bitmap.Dispose();
      throw new IngestionRejectedException(result == SKCodecResult.IncompleteInput ? RenderLimits.TruncatedMessage : RenderLimits.DamagedImageMessage);
    }
  }

  private static SKCodec CreateCodec(byte[] image)
  {
    // The memory stream copies the bytes, and the codec owns (and disposes) the stream.
    SKCodec? codec = SKCodec.Create(new SKMemoryStream(image), out SKCodecResult result);
    return codec ?? throw new IngestionRejectedException(result == SKCodecResult.IncompleteInput ? RenderLimits.TruncatedMessage : RenderLimits.DamagedImageMessage);
  }
}