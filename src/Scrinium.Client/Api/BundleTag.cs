namespace Scrinium.Client.Api;

/// <summary>A tag on a document (POC-5).</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">The tag's name.</param>
/// <param name="Color">The palette colour's name.</param>
/// <param name="Archived"><c>true</c> when the tag is archived.</param>
/// <param name="CanRemove">Whether the user may remove it (the server's <c>TagChangePolicy</c>).</param>
public sealed record BundleTag(Guid Id, string Name, string Color, bool Archived, bool CanRemove);