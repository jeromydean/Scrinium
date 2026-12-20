using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>A bundle's sheets in viewing order.</summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="DocumentNumber">The bundle's document number.</param>
/// <param name="Sheets">The bundle's sheets ordered by <see cref="Sheet.Position"/>; page 1 first.</param>
public sealed record BundleSheets(Identity BundleId, long DocumentNumber, IReadOnlyList<Sheet> Sheets);