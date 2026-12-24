using Scrinium.Client.Api;

namespace Scrinium.DocumentGenerator.Load;

/// <summary>What one simulated user does (ADMIN-4): a search with its filter counts, and maybe more.</summary>
/// <param name="Kind">What they search for.</param>
/// <param name="Query">The search box text.</param>
/// <param name="Sort">The order of the results.</param>
/// <param name="LoadsNextPage">Whether they scroll to the second page, when there is one.</param>
/// <param name="OpensSimilar">Whether they ask for documents like the first hit, when there is one.</param>
public sealed record SearchAction(SearchActionKind Kind, string Query, SearchSort Sort, bool LoadsNextPage, bool OpensSimilar);