namespace Scrinium.DocumentGenerator.Samples;

/// <summary>One row of an export's <c>manifest.csv</c>: a written file and the document it holds.</summary>
/// <param name="Number">The document's number.</param>
/// <param name="Path">The file's path in the export folder.</param>
/// <param name="OriginalFileName">The file name the document is uploaded with.</param>
/// <param name="Format">The format, e.g. <c>pdf</c>.</param>
/// <param name="ContentType">The content type an upload declares.</param>
/// <param name="Bytes">The file's size.</param>
/// <param name="Sha256">The SHA-256 of the file, in lower-case hex.</param>
/// <param name="Pages">How many pages (sheets, slides, frames) it has.</param>
/// <param name="Scanned">Whether it is an image with no text layer.</param>
/// <param name="Kind">What the document is, e.g. <c>Invoice</c>.</param>
/// <param name="Industry"><c>business</c> or <c>medical</c>.</param>
/// <param name="Group">The bundle group: the number of its first document.</param>
/// <param name="GroupPosition">The position in the group; 1 creates the bundle.</param>
/// <param name="Uploader"><c>user</c> or <c>admin</c>.</param>
/// <param name="Title">The document's title.</param>
/// <param name="Author">The author in the file's properties; empty when it has none.</param>
/// <param name="Created">The creation time in the file's properties (ISO 8601, UTC); empty when it has none.</param>
/// <param name="PatientId">The synthetic patient id of a medical document; empty otherwise.</param>
/// <param name="BarcodeType">The type of the barcode on it (ING-8), e.g. <c>code128</c>; empty when it has none.</param>
/// <param name="BarcodeValue">What the barcode holds; empty when it has none.</param>
/// <param name="BarcodePage">The page the barcode is on, from 1; empty when it has none.</param>
public sealed record ManifestRow(
  int Number,
  string Path,
  string OriginalFileName,
  string Format,
  string ContentType,
  long Bytes,
  string Sha256,
  int Pages,
  bool Scanned,
  string Kind,
  string Industry,
  int Group,
  int GroupPosition,
  string Uploader,
  string Title,
  string Author,
  string Created,
  string PatientId,
  string BarcodeType,
  string BarcodeValue,
  string BarcodePage);