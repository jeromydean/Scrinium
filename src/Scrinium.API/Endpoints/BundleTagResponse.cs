namespace Scrinium.API.Endpoints;

/// <summary>One of a bundle's tags in the inspector (POC-5).</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Color">Its colour's name.</param>
/// <param name="Archived"><c>true</c> when archived.</param>
/// <param name="CanRemove">Whether <c>TagChangePolicy</c> lets the caller remove it (the chip's ✕).</param>
/// <param name="Kind"><c>tag</c> or <c>access</c> (POC-5b).</param>
public sealed record BundleTagResponse(Guid Id, string Name, string Color, bool Archived, bool CanRemove, string Kind);