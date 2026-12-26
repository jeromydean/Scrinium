using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.DocumentGenerator.Samples;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.DocumentGenerator.Tests;

// ING-8: barcodes on random documents of the sample set.
public sealed class SampleBarcodeTests
{
  private const int Seed = 1;

  [Fact]
  public void Enumerate_Barcodes_AreOnAboutThreeInTenOfTheBackgroundPdfsAndNowhereElse()
  {
    List<SampleDocument> documents = [.. SampleCorpus.Enumerate(Seed, 2000)];
    List<SampleDocument> able = [.. documents.Where(d => d.Number >= SampleCorpus.FirstBackground && d.Format == SampleFormat.Pdf)];

    Assert.InRange(able.Count(d => d.Barcode is not null) / (double)able.Count, 0.25, 0.35);
    Assert.All(documents.Except(able), d => Assert.Null(d.Barcode));
    Assert.All(able, d => Assert.InRange(d.Barcode?.Page ?? 1, 1, d.PageCount));
    Assert.Equal(
      [BarcodeType.Code128, BarcodeType.Code39, BarcodeType.Ean13, BarcodeType.Itf14, BarcodeType.Qr, BarcodeType.DataMatrix],
      able.Select(d => d.Barcode?.Type).OfType<BarcodeType>().Distinct().Order());
  }

  [Fact]
  public void Enumerate_ScansAndFast_CanHaveBarcodesToo()
  {
    Assert.Contains(SampleCorpus.Enumerate(Seed, 300, scanShare: 1), d => d.Number > 100 && d.Scanned && d.Barcode is not null);
    Assert.Contains(SampleCorpus.Enumerate(Seed, 300, fast: true), d => d.Barcode is not null);
  }

  [Fact]
  public void For_SameSeedAndNumber_GivesTheSameBarcode()
  {
    Assert.Equal(
      Enumerable.Range(101, 100).Select(n => SampleBarcode.For(Seed, n, "INV-2025-000001", 3)),
      Enumerable.Range(101, 100).Select(n => SampleBarcode.For(Seed, n, "INV-2025-000001", 3)));
    Assert.NotEqual(
      Enumerable.Range(101, 100).Select(n => SampleBarcode.For(Seed, n, "INV-2025-000001", 3)),
      Enumerable.Range(101, 100).Select(n => SampleBarcode.For(Seed + 1, n, "INV-2025-000001", 3)));
  }

  [Fact]
  public void For_NoPages_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => SampleBarcode.For(Seed, 101, "INV-2025-000001", 0));
  }

  [Theory]
  [InlineData(0, 2)]
  [InlineData(1, 1)]
  public void Bytes_DocumentsWithEachBarcodeType_CanBeReadBack(double scanShare, int perType)
  {
    // A few of each type, because reading a page takes a while.
    List<SampleDocument> documents = [.. SampleCorpus.Enumerate(Seed, 1500, scanShare).Where(d => d.Barcode is not null)
      .GroupBy(d => d.Barcode?.Type).SelectMany(g => g.OrderByDescending(d => d.Pages[(d.Barcode?.Page ?? 1) - 1].Count).Take(perType))];

    Assert.True(documents.Count >= 6);
    Assert.All(documents, d =>
    {
      SampleBarcode barcode = Assert.IsType<SampleBarcode>(d.Barcode);

      IReadOnlyList<RenderedBarcode> found = BarcodeReader.Run(SampleWriter.Bytes(d), [barcode.Page - 1], BarcodeTypes.Default).Barcodes ?? [];

      Assert.Equal((barcode.Page - 1, barcode.Type.ToString(), barcode.Value), Assert.Single(found.Select(f => (f.SourceIndex, f.Type, f.Value))));
    });
  }
}