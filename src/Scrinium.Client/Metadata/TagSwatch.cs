namespace Scrinium.Client.Metadata;

/// <summary>One palette colour's chip and text colours in each theme (POC-5), as <c>#RRGGBB</c>.</summary>
/// <param name="Name">The colour's name as the API sends it, e.g. <c>teal</c>.</param>
/// <param name="LightChip">The chip's background in the light theme.</param>
/// <param name="LightText">The chip's text in the light theme.</param>
/// <param name="DarkChip">The chip's background in the dark theme.</param>
/// <param name="DarkText">The chip's text in the dark theme.</param>
public sealed record TagSwatch(string Name, string LightChip, string LightText, string DarkChip, string DarkText);