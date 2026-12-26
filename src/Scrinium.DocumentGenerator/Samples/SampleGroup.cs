namespace Scrinium.DocumentGenerator.Samples;

/// <summary>A department group of the dev realm (docker/keycloak/import) that the sample Access tags name.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Id">Its id in Keycloak.</param>
public sealed record SampleGroup(string Name, string Id);