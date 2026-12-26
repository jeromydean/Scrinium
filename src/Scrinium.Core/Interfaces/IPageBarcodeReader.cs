using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads the barcodes on the pages of a file (ING-8).</summary>
public interface IPageBarcodeReader
{
  /// <summary>Reads the barcodes on some pages.</summary>
  /// <param name="source">The PDF, TIFF, JPEG or PNG file. The caller keeps ownership; it is not disposed.</param>
  /// <param name="sourceIndexes">The 0-based pages to read.</param>
  /// <param name="types">The barcode types to read.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <returns>
  /// The barcodes, in the order of the pages and from the top of each page to the bottom; or <c>null</c> when the pages
  /// could not be read (which is logged). One bad page fails the whole call, so the caller may try the pages one by one.
  /// </returns>
  Task<IReadOnlyList<FoundBarcode>?> ReadAsync(Stream source, IReadOnlyList<int> sourceIndexes, IReadOnlyCollection<BarcodeType> types, CancellationToken ct = default);
}