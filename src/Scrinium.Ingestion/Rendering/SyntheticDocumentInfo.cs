namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// The document properties a synthetic file carries: a PDF's <c>/Info</c> dictionary
/// (<see cref="SyntheticPdf.CreateTextDocument"/>), or an Office file's core properties
/// (<see cref="Conversion.SyntheticOfficeFiles"/>). A property left <c>null</c> is not written.
/// </summary>
/// <param name="Title">The title.</param>
/// <param name="Author">The author.</param>
/// <param name="Subject">The subject.</param>
/// <param name="Keywords">The keywords, in one string.</param>
/// <param name="Creator">The application that made the original (PDF <c>/Creator</c>; not written to Office files).</param>
/// <param name="Producer">The application that wrote the file (PDF <c>/Producer</c>; not written to Office files).</param>
/// <param name="Created">When the document was created.</param>
/// <param name="Modified">When the document was last changed.</param>
public sealed record SyntheticDocumentInfo(
  string? Title = null,
  string? Author = null,
  string? Subject = null,
  string? Keywords = null,
  string? Creator = null,
  string? Producer = null,
  DateTimeOffset? Created = null,
  DateTimeOffset? Modified = null);