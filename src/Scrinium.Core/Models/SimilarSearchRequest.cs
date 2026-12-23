using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// Asks for the bundles whose page text is most like one bundle's (SEARCH-19). The bundle itself is never among the
/// answers.
/// </summary>
/// <param name="BundleId">The bundle to compare with.</param>
/// <param name="SheetIds">The bundle's sheets whose page text is compared (its first pages); at least one.</param>
/// <param name="Limit">The most bundles to return (1 or more).</param>
public sealed record SimilarSearchRequest(Identity BundleId, IReadOnlyList<Identity> SheetIds, int Limit);