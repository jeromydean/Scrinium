using Scrinium.Client.Api;

namespace Scrinium.Client.Home;

/// <summary>One document type's uploads per period, from a facets call with that type as its filter (UI-23a).</summary>
/// <param name="TypeId">The document type.</param>
/// <param name="Name">Its name.</param>
/// <param name="ColorSlot">Its colour, 0 to 3 (<see cref="TypeColorSlots"/>).</param>
/// <param name="Uploaded">Its histogram.</param>
public sealed record TypeCounts(Guid TypeId, string Name, int ColorSlot, FacetHistogram Uploaded);