namespace Scrinium.Client.ViewModels;

/// <summary>A long filter list's rows (POC-6, <see cref="FacetOptions"/>), and whether "Show all" would add more.</summary>
/// <typeparam name="T">The option type.</typeparam>
/// <param name="Rows">The rows shown, in order.</param>
/// <param name="HasMore"><c>true</c> when more options exist than the rows show.</param>
public sealed record FacetRows<T>(IReadOnlyList<T> Rows, bool HasMore);