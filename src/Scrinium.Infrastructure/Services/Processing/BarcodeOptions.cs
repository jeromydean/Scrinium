using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>Settings of the Barcodes stage (ING-8), under <c>Processing:Barcodes</c>.</summary>
public sealed class BarcodeOptions
{
  /// <summary>Whether pages are searched for barcodes. Turned off, the stage finishes at once and stores none.</summary>
  public bool Enabled { get; set; } = true;

  /// <summary>
  /// The barcode types to read, as <see cref="BarcodeType"/> names ignoring case. Empty (the default) means
  /// <see cref="BarcodeTypes.Default"/>; the configured names replace that list.
  /// </summary>
  public IReadOnlyList<string> Formats { get; set; } = [];

  /// <summary>The types <see cref="Formats"/> asks for, each once.</summary>
  /// <exception cref="FormatException">A name is unknown; <see cref="ProcessingOptionsValidator"/> finds that at startup.</exception>
  public IReadOnlyList<BarcodeType> TypesToRead() => Formats.Count == 0
    ? BarcodeTypes.Default
    : Formats
      .Select(name => BarcodeTypes.TryParse(name, out BarcodeType type) ? type : throw new FormatException($"Unknown barcode type '{name}'."))
      .Distinct()
      .ToList();
}