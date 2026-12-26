using Microsoft.Extensions.Time.Testing;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class PageBarcodeItemTests
{
  private readonly FakeTimeProvider _time = new();

  [Fact]
  public async Task MarkCopied_Once_SaysCopiedForTheUsualTime()
  {
    PageBarcodeItem item = new("QR code", "https://example.com/1", _time);
    Assert.Equal(("Copy", "Copy QR code https://example.com/1"), (item.CopyText, item.CopyAccessibleName));

    item.MarkCopied();

    Assert.Equal(("Copied", "Barcode copied"), (item.CopyText, item.CopyAccessibleName));
    _time.Advance(InspectorViewModel.CopiedDuration);
    await item.CopiedExpiry;
    Assert.Equal("Copy", item.CopyText);
  }

  [Fact]
  public async Task MarkCopied_AgainWhileCopied_StartsTheTimeAgain()
  {
    PageBarcodeItem item = new("QR code", "1", _time);
    item.MarkCopied();
    Task firstExpiry = item.CopiedExpiry;
    _time.Advance(InspectorViewModel.CopiedDuration / 2);

    item.MarkCopied();
    _time.Advance(InspectorViewModel.CopiedDuration / 2);
    await firstExpiry;

    Assert.True(item.IsCopied);
    _time.Advance(InspectorViewModel.CopiedDuration / 2);
    await item.CopiedExpiry;
    Assert.False(item.IsCopied);
  }

  [Fact]
  public void Constructor_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new PageBarcodeItem(null!, "1", _time)); // Null is the case under test.
    Assert.Throws<ArgumentNullException>(() => new PageBarcodeItem("QR code", null!, _time)); // As above.
  }
}