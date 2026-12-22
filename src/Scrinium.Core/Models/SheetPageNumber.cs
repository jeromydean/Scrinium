using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>A sheet's page number in the bundle it belongs to now.</summary>
/// <param name="SheetId">The sheet.</param>
/// <param name="BundleId">The bundle the sheet belongs to now.</param>
/// <param name="PageNumber">The sheet's 1-based rank by <see cref="Sheet.Position"/> within that bundle.</param>
public sealed record SheetPageNumber(Identity SheetId, Identity BundleId, int PageNumber);