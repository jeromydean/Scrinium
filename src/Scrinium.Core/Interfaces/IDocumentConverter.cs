using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Interfaces;

/// <summary>Converts an Office or text file to PDF (CONV-1). Runs in the processing worker only.</summary>
public interface IDocumentConverter
{
  /// <summary>Converts a file to PDF.</summary>
  /// <param name="content">The file's bytes.</param>
  /// <param name="extension">The extension that tells the converter the format, with its dot, e.g. <c>.docx</c>. It comes from <see cref="ContentTypes"/>, never from the uploader's file name.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <returns>The PDF. Dispose it once it is stored.</returns>
  /// <exception cref="IngestionRejectedException">The file can't be converted and trying again won't help (password-protected, a bad request, a result over <see cref="ConversionLimits.MaxOutputBytes"/>).</exception>
  Task<ConvertedDocument> ConvertToPdfAsync(Stream content, string extension, CancellationToken ct = default);
}