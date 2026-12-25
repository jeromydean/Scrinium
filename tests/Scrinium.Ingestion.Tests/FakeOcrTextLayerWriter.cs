using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// A text layer writer for pipeline tests, whose page PDFs are a few marker bytes: it appends <see cref="Marker"/>
/// unless the page already ends with it (as the real writer leaves a page with a layer unchanged), and records each call. Safe for concurrent use.
/// </summary>
public sealed class FakeOcrTextLayerWriter : IOcrTextLayerWriter
{
  /// <summary>The byte appended to a page PDF that gets a layer.</summary>
  public const byte Marker = 0xAA;

  private readonly Lock _gate = new();

  /// <summary>Each call's page PDF and OCR page, in order.</summary>
  public List<(byte[] PagePdf, OcrPage Page)> Calls { get; } = new();

  /// <summary>A page PDF's bytes once it has a layer.</summary>
  public static byte[] Layered(byte[] pagePdf) => [.. pagePdf, Marker];

  /// <inheritdoc />
  public byte[] Apply(byte[] pagePdf, OcrPage page)
  {
    ArgumentNullException.ThrowIfNull(pagePdf);
    ArgumentNullException.ThrowIfNull(page);
    lock (_gate)
    {
      Calls.Add((pagePdf, page));
    }

    return pagePdf.Length > 0 && pagePdf[^1] == Marker ? pagePdf : Layered(pagePdf);
  }
}