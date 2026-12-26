using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.Ingestion.Tests;

/// <summary>A barcode reader for pipeline tests: it finds <see cref="Barcodes"/>, fails for <see cref="FailingPages"/>, and records its calls.</summary>
public sealed class FakePageBarcodeReader : IPageBarcodeReader
{
  /// <summary>Corners for barcodes whose place doesn't matter.</summary>
  public static readonly BarcodeCorners Corners = new(new(0.1, 0.2), new(0.5, 0.2), new(0.5, 0.3), new(0.1, 0.3));

  /// <summary>The barcodes of every file; those on the pages asked for are returned.</summary>
  public List<FoundBarcode> Barcodes { get; } = new();

  /// <summary>Pages that make a call fail, as a crash of the child process does.</summary>
  public HashSet<int> FailingPages { get; } = new();

  /// <summary>The pages of each call, in order.</summary>
  public List<IReadOnlyList<int>> Calls { get; } = new();

  /// <summary>The types asked for in the last call.</summary>
  public IReadOnlyCollection<BarcodeType> Types { get; private set; } = [];

  /// <summary>The bytes of the file in the last call.</summary>
  public byte[] Source { get; private set; } = [];

  /// <summary>Runs before each call.</summary>
  public Func<Task>? BeforeEach { get; set; }

  /// <summary>Adds a barcode to find.</summary>
  public void Add(int sourceIndex, string value, BarcodeType type = BarcodeType.Code128) =>
    Barcodes.Add(new FoundBarcode(sourceIndex, type, value, Corners));

  /// <inheritdoc />
  public async Task<IReadOnlyList<FoundBarcode>?> ReadAsync(Stream source, IReadOnlyList<int> sourceIndexes, IReadOnlyCollection<BarcodeType> types, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(source);
    if (BeforeEach is not null)
    {
      await BeforeEach();
    }

    Calls.Add(sourceIndexes);
    Types = types;
    using (MemoryStream copy = new())
    {
      await source.CopyToAsync(copy, ct);
      Source = copy.ToArray();
    }

    return sourceIndexes.Any(FailingPages.Contains) ? null : Barcodes.Where(b => sourceIndexes.Contains(b.SourceIndex)).ToList();
  }
}