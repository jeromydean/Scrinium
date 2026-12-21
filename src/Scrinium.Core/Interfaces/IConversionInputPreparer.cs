using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Checks an original before it is converted to PDF and gives the bytes to send to the converter
/// (CONV-1). The stored original never changes; only what the converter gets may differ (e.g. a text
/// file re-encoded as UTF-8).
/// </summary>
public interface IConversionInputPreparer
{
  /// <summary>Checks the original and returns the bytes to convert.</summary>
  /// <param name="original">The stored original's bytes.</param>
  /// <param name="contentType">The original's stored content type, one that <see cref="ContentTypes.NeedsConversion"/>.</param>
  /// <returns>The bytes to send to the converter; may be <paramref name="original"/> itself.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="contentType"/> is null.</exception>
  /// <exception cref="IngestionRejectedException">The file must not be converted (macro-enabled, password-protected, damaged, mislabelled).</exception>
  ReadOnlyMemory<byte> Prepare(ReadOnlyMemory<byte> original, string contentType);
}