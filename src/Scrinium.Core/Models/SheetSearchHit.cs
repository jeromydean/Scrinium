using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>A sheet that matched a search, with the bundle it belongs to.</summary>
/// <param name="SheetId">The matching sheet.</param>
/// <param name="RootId">The root sheet (bundle) the sheet belongs to; equals <paramref name="SheetId"/> for a root.</param>
/// <param name="SequenceNumber">The sheet's position in its bundle.</param>
/// <param name="DocumentNumber">The bundle's document number (the root sheet's), or <c>null</c> when the root is not in the index.</param>
public sealed record SheetSearchHit(Identity SheetId, Identity RootId, int SequenceNumber, long? DocumentNumber);