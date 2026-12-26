using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>A sheet's page text and where it came from (UI-14), and the barcodes on the page (ING-8).</summary>
/// <param name="SheetId">The sheet.</param>
/// <param name="Text">The page's text (empty when the page has none), or <c>null</c> when not extracted yet.</param>
/// <param name="Source">Where the text came from; <c>null</c> exactly when <paramref name="Text"/> is.</param>
public sealed record SheetText(Identity SheetId, string? Text, PageTextSource? Source)
{
  /// <summary>The barcodes on the page (ING-8), in order; empty when it has none or they were not read yet.</summary>
  public IReadOnlyList<PageBarcode> Barcodes { get; init; } = [];
}