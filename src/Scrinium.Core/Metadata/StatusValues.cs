namespace Scrinium.Core.Metadata;

/// <summary>A status's values as its events record them (WORK-1).</summary>
/// <param name="Name">The name.</param>
/// <param name="Category">The category's name (<see cref="StatusRules.CategoryName"/>).</param>
/// <param name="Description">The description, or <c>null</c>.</param>
/// <param name="Archived"><c>true</c> when archived.</param>
public sealed record StatusValues(string Name, string Category, string? Description, bool Archived);