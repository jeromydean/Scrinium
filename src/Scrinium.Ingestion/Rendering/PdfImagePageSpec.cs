using SkiaSharp;

namespace Scrinium.Ingestion.Rendering;

/// <summary>One page of <see cref="PdfImagePage.CreateDocument"/>: an image filling a page of the given size.</summary>
/// <param name="Image">The image, as stored (before <paramref name="Origin"/> is applied).</param>
/// <param name="PageWidth">The width of the page in points, as the image is shown.</param>
/// <param name="PageHeight">The height of the page in points, as the image is shown.</param>
/// <param name="Origin">How the stored image is turned to be shown (EXIF orientation).</param>
public sealed record PdfImagePageSpec(PdfImage Image, double PageWidth, double PageHeight, SKEncodedOrigin Origin = SKEncodedOrigin.TopLeft);