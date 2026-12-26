using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class BundleIndexEntryTests
{
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

  [Fact]
  public void FromSheets_SheetsOfTwoBundles_MakesOneEntryPerBundleInPositionOrder()
  {
    Identity first = Identity.FromGuid(Guid.NewGuid());
    Identity second = Identity.FromGuid(Guid.NewGuid());
    SheetIndexEntry late = Entry(first, 3072);
    SheetIndexEntry other = Entry(second, 1024);
    SheetIndexEntry early = Entry(first, 1024);

    IReadOnlyList<BundleIndexEntry> entries = BundleIndexEntry.FromSheets([late, other, early]);

    Assert.Equal([first, second], entries.Select(e => e.BundleId));
    Assert.Equal([early, late], entries[0].Sheets);
    Assert.Equal([other], entries[1].Sheets);
  }

  [Fact]
  public void FromSheets_NoSheets_MakesNoEntry()
  {
    Assert.Empty(BundleIndexEntry.FromSheets([]));
  }

  [Fact]
  public void IsEmpty_BatchWithOnlyAnEntryOrAnEntryDelete_IsFalse()
  {
    Identity bundle = Identity.FromGuid(Guid.NewGuid());

    Assert.True(SearchIndexBatch.Empty.IsEmpty);
    Assert.False((SearchIndexBatch.Empty with { Bundles = BundleIndexEntry.FromSheets([Entry(bundle, 1024)]) }).IsEmpty);
    Assert.False((SearchIndexBatch.Empty with { BundleEntryDeletes = [bundle] }).IsEmpty);
  }

  private static SheetIndexEntry Entry(Identity bundle, long position)
  {
    Identity file = Identity.FromGuid(Guid.NewGuid());
    return new SheetIndexEntry(
      Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle, position, file, 0, UploadedAt, Identity.FromGuid(Guid.NewGuid())),
      1,
      SourceFile.CreateOriginal(file, "blob", "a.pdf", "application/pdf", 1, new string('a', 64), 1),
      [],
      []);
  }
}