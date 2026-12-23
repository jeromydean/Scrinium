namespace Scrinium.API.Endpoints;

/// <summary>One of a search hit's tags (POC-5).</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Color">Its colour's name, e.g. <c>teal</c>.</param>
/// <param name="Kind"><c>tag</c> or <c>access</c> (POC-5b).</param>
public sealed record SearchHitTagResponse(Guid Id, string Name, string Color, string Kind);