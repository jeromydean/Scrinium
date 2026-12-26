namespace Scrinium.DocumentGenerator.Samples;

/// <summary>An Access tag of the sample set: it gives one dev group Write, and that group may remove it.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Color">Its palette colour's name.</param>
/// <param name="GroupName">The dev realm's group.</param>
/// <param name="GroupId">The group's id in Keycloak (docker/keycloak/import).</param>
public sealed record SampleAccessTag(string Name, string Color, string GroupName, string GroupId);