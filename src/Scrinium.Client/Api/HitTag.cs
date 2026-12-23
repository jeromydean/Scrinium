namespace Scrinium.Client.Api;

/// <summary>A tag on a search hit (POC-5).</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">The tag's name.</param>
/// <param name="Color">The palette colour's name, e.g. "teal".</param>
public sealed record HitTag(Guid Id, string Name, string Color);