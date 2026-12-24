namespace Scrinium.Ingestion.Rendering;

/// <summary>The straightened copy the <c>render</c> command made of a page (ING-10), as its manifest lists it.</summary>
/// <param name="File">The name of the copy's one-page PDF in the output directory.</param>
/// <param name="SkewDegrees">How far the page's text is tilted, counter-clockwise.</param>
/// <param name="ImageWidth">The copy's width in pixels.</param>
/// <param name="ImageHeight">The copy's height in pixels.</param>
/// <param name="PageWidth">The width in pixels of the page image it was made from.</param>
/// <param name="PageHeight">The height in pixels of the page image it was made from.</param>
public sealed record StraightenedPageFile(string File, double SkewDegrees, int ImageWidth, int ImageHeight, int PageWidth, int PageHeight);