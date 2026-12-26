using Scrinium.Ingestion.Rendering;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// One document of the sample set (<see cref="SampleCorpus"/>): what it is, who uploads it, which bundle group it
/// belongs to, and its text. <see cref="SampleWriter.Bytes"/> turns it into the file.
/// </summary>
/// <param name="Number">The document's number in the set, from 1.</param>
/// <param name="FileName">The file name it is uploaded with.</param>
/// <param name="Format">The file format.</param>
/// <param name="Kind">What the document is.</param>
/// <param name="Industry">Business or medical.</param>
/// <param name="Uploader">The dev user that uploads it.</param>
/// <param name="Group">The bundle group: the number of the group's first document, which creates the bundle.</param>
/// <param name="GroupPosition">The position in the group, from 1; 1 creates the bundle, the rest append to it.</param>
/// <param name="Pages">
/// The text of each page (a sheet of a spreadsheet, a slide of a presentation). In a table line, tabs separate the
/// cells. A line starting with <see cref="SyntheticPdf.HeadingPrefix"/> is a heading.
/// </param>
/// <param name="Info">The document properties, or <c>null</c> when the file has none.</param>
/// <param name="Scanned">Whether the file is an image with no text layer, so every page needs OCR.</param>
/// <param name="Title">The document's title as it appears on its first page.</param>
/// <param name="PatientId">For a medical document, the synthetic patient id (<c>SYN-MRN-…</c>); otherwise <c>null</c>.</param>
/// <param name="Reference">The document's own reference number (e.g. <c>INV-2025-000042</c>), unique in the set.</param>
public sealed record SampleDocument(
  int Number,
  string FileName,
  SampleFormat Format,
  SampleKind Kind,
  SampleIndustry Industry,
  SampleUploader Uploader,
  int Group,
  int GroupPosition,
  IReadOnlyList<IReadOnlyList<string>> Pages,
  SyntheticDocumentInfo? Info,
  bool Scanned,
  string Title,
  string? PatientId,
  string Reference)
{
  /// <summary>The barcode on one of its pages (ING-8), or <c>null</c> for most documents.</summary>
  public SampleBarcode? Barcode { get; init; }

  /// <summary>The date in its text, e.g. the invoice date (WORK-1).</summary>
  public required DateOnly Date { get; init; }

  /// <summary>How many pages the document has.</summary>
  public int PageCount => Pages.Count;

  /// <summary>The content type the upload declares.</summary>
  public string ContentType => SampleFormats.ContentType(Format);

  /// <summary>Whether this document creates its bundle (it is the first of its group).</summary>
  public bool CreatesBundle => GroupPosition == 1;

  /// <summary>Every line of every page, for searching the text in tests and checks.</summary>
  public IEnumerable<string> AllLines => Pages.SelectMany(page => page);
}