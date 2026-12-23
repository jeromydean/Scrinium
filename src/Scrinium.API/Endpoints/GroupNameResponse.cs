namespace Scrinium.API.Endpoints;

/// <summary>A group named in an Access tag's delegation or the routing map (POC-5b).</summary>
/// <param name="Id">The group's principal id.</param>
/// <param name="Name">Its name.</param>
public sealed record GroupNameResponse(Guid Id, string Name);
