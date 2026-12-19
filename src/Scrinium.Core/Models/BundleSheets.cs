using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>A bundle's sheets in viewing order.</summary>
/// <param name="BundleId">The bundle, which is its root sheet's id.</param>
/// <param name="DocumentNumber">The bundle's document number (the root sheet's number).</param>
/// <param name="Sheets">The root sheet first, then its children ordered by <see cref="Sheet.SequenceNumber"/>.</param>
public sealed record BundleSheets(Identity BundleId, long DocumentNumber, IReadOnlyList<Sheet> Sheets);