namespace Scrinium.Client.Api;

/// <summary>
/// What to create or change on a list entry (POC-5). On a change, a field left <c>null</c> stays as it is and an empty
/// description clears it. Document types ignore <see cref="Color"/>.
/// </summary>
/// <param name="Name">The name.</param>
/// <param name="Color">A tag's palette colour name, e.g. <c>teal</c>.</param>
/// <param name="Description">The description; empty clears it.</param>
public sealed record ListEntryChange(string? Name, string? Color, string? Description);