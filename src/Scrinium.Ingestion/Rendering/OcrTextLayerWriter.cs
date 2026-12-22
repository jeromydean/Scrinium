using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Rendering;

/// <summary>Writes the OCR text layer with <see cref="OcrTextLayer"/> (VIEW-2).</summary>
public sealed class OcrTextLayerWriter : IOcrTextLayerWriter
{
  /// <inheritdoc />
  public byte[] Apply(byte[] pagePdf, OcrPage page) => OcrTextLayer.Apply(pagePdf, page);
}