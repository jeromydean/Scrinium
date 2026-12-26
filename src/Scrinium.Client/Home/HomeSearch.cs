namespace Scrinium.Client.Home;

/// <summary>The search a click on Home opens (UI-23a): an empty query with only these filters.</summary>
/// <param name="From">The first upload day, or <c>null</c> for any.</param>
/// <param name="To">The last upload day, or <c>null</c> for any.</param>
/// <param name="TypeId">The document type, or <c>null</c> for any.</param>
/// <param name="TypeName">Its name, for a type the lists don't hold.</param>
/// <param name="RoutedToMe">Whether only documents routed to the user are wanted.</param>
public sealed record HomeSearch(DateOnly? From = null, DateOnly? To = null, Guid? TypeId = null, string? TypeName = null, bool RoutedToMe = false);