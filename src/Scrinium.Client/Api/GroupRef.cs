namespace Scrinium.Client.Api;

/// <summary>A group named by an Access tag or the routing map (POC-5b).</summary>
/// <param name="Id">The group's principal id.</param>
/// <param name="Name">Its name.</param>
public sealed record GroupRef(Guid Id, string Name);
