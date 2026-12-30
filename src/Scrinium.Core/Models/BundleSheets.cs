using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>A bundle's sheets in viewing order.</summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="DocumentNumber">The bundle's document number.</param>
/// <param name="SheetIds">The ids of the bundle's sheets in viewing order; page 1 first.</param>
public sealed record BundleSheets(Identity BundleId, long DocumentNumber, IReadOnlyList<Identity> SheetIds);