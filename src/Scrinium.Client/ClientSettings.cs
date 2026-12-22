namespace Scrinium.Client;

/// <summary>The settings read from the command line.</summary>
/// <param name="ApiBaseUrl">The API's base address, ending with <c>/</c>.</param>
/// <param name="Authority">The OpenID Connect issuer, e.g. the Keycloak realm URL.</param>
/// <param name="HidePlanned"><c>true</c> to hide the planned parts shown disabled (UI-28; <c>--hide-planned</c>).</param>
public sealed record ClientSettings(Uri ApiBaseUrl, Uri Authority, bool HidePlanned = false);