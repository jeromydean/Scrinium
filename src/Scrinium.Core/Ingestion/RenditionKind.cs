namespace Scrinium.Core.Ingestion;

/// <summary>The pre-rendered forms kept for every page of a source file.</summary>
public enum RenditionKind
{
  /// <summary>Small, highly compressed image for grid and list views.</summary>
  Thumbnail,

  /// <summary>Medium-resolution image for quick side-panel viewing.</summary>
  Preview,

  /// <summary>
  /// The viewing copy: the page as a single-page PDF, shown by the viewer (pdf.js). For a PDF source
  /// it is the page itself (vector, sharp at any zoom); for an image frame it is the image wrapped
  /// in a one-page PDF without re-encoding loss.
  /// </summary>
  Page,
}