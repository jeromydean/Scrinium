using System.Globalization;
using Scrinium.Core.Ingestion;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Renders a source file: tells its format by its leading bytes, opens it, checks the limits
/// (<see cref="RenderLimits"/>), and writes each requested rendition into an output directory as
/// <c>&lt;index&gt;-&lt;kind&gt;.&lt;ext&gt;</c>. The <c>render</c> command runs this in a child process.
/// </summary>
public static class DocumentRenderer
{
  /// <summary>Opens a PDF, TIFF, JPEG or PNG, told apart by its leading bytes (the declared type is not trusted).</summary>
  /// <param name="source">The file's bytes.</param>
  /// <exception cref="IngestionRejectedException">The file is none of those formats, or can't be opened.</exception>
  public static IPageSource Open(byte[] source)
  {
    ArgumentNullException.ThrowIfNull(source);

    ReadOnlySpan<byte> header = source.AsSpan(0, Math.Min(source.Length, FileSignature.HeaderLength));
    if (FileSignature.Matches(header, ContentTypes.Pdf))
    {
      return PdfPageRenderer.Open(source);
    }

    if (FileSignature.Matches(header, ContentTypes.Tiff))
    {
      return TiffPageRenderer.Open(source);
    }

    if (FileSignature.Matches(header, ContentTypes.Jpeg) || FileSignature.Matches(header, ContentTypes.Png))
    {
      return ImagePageRenderer.Open(source);
    }

    throw new IngestionRejectedException(RenderLimits.UnknownFormatMessage);
  }

  /// <summary>Renders what <paramref name="request"/> asks for into <paramref name="outputDirectory"/>.</summary>
  /// <param name="source">The file's bytes.</param>
  /// <param name="request">The pages and kinds; pages past the end of the file are skipped.</param>
  /// <param name="outputDirectory">An existing directory for the files.</param>
  /// <returns>The manifest of what was written (not yet saved).</returns>
  /// <exception cref="IngestionRejectedException">The file can't be rendered.</exception>
  public static RenderManifest Render(byte[] source, RenderRequest request, string outputDirectory)
  {
    ArgumentNullException.ThrowIfNull(source);
    ArgumentNullException.ThrowIfNull(request);
    ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);

    using (IPageSource document = Open(source))
    {
      IReadOnlyList<int> pages = request.PagesOf(document.PageCount);
      Dictionary<int, string> thumbnails = request.Includes(RenditionKind.Thumbnail)
        ? WriteImages(document, pages, RenditionKind.Thumbnail, RenderLimits.ThumbnailSide, RenderLimits.ThumbnailQuality, outputDirectory)
        : [];
      Dictionary<int, string> previews = request.Includes(RenditionKind.Preview)
        ? WriteImages(document, pages, RenditionKind.Preview, RenderLimits.PreviewSide, RenderLimits.PreviewQuality, outputDirectory)
        : [];

      List<RenderedPageFiles> files = new(pages.Count);
      foreach (int index in pages)
      {
        string? page = null;
        if (request.Includes(RenditionKind.Page))
        {
          page = FileNameFor(index, RenditionKind.Page);
          File.WriteAllBytes(Path.Combine(outputDirectory, page), document.CreatePagePdf(index));
        }

        files.Add(new RenderedPageFiles(index, thumbnails.GetValueOrDefault(index), page, previews.GetValueOrDefault(index)));
      }

      return new RenderManifest(RenderManifest.Rendered, null, document.PageCount, files);
    }
  }

  /// <summary>The output file name of one rendition, e.g. <c>0-thumbnail.jpg</c> or <c>3-page.pdf</c>.</summary>
  public static string FileNameFor(int sourceIndex, RenditionKind kind) =>
    string.Format(
      CultureInfo.InvariantCulture,
      "{0}-{1}{2}",
      sourceIndex,
      RenderJob.KindName(kind),
      kind == RenditionKind.Page ? ".pdf" : RenderLimits.ImageExtension);

  private static Dictionary<int, string> WriteImages(IPageSource document, IReadOnlyList<int> pages, RenditionKind kind, int longerSide, int quality, string outputDirectory)
  {
    Dictionary<int, string> written = [];
    foreach ((int index, byte[] jpeg) in document.RenderImages(pages, longerSide, quality))
    {
      string name = FileNameFor(index, kind);
      File.WriteAllBytes(Path.Combine(outputDirectory, name), jpeg);
      written[index] = name;
    }

    return written;
  }
}