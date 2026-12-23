namespace Scrinium.Client;

/// <summary>The settings read from <c>appsettings.json</c> (<see cref="ClientConfiguration"/>) and the command line (<see cref="ClientArguments"/>).</summary>
/// <param name="ApiBaseUrl">The API's base address, ending with <c>/</c>.</param>
/// <param name="Authority">The OpenID Connect issuer, e.g. the Keycloak realm URL.</param>
/// <param name="HidePlanned"><c>true</c> to hide the planned parts shown disabled (UI-28; <c>--hide-planned</c>).</param>
/// <param name="UserGuideUrl">Where the Help menu's User guide leads (HELP-1); <c>null</c> for <see cref="ScriniumClientOptions.DefaultUserGuideUrl"/>.</param>
public sealed record ClientSettings(Uri ApiBaseUrl, Uri Authority, bool HidePlanned = false, Uri? UserGuideUrl = null)
{
  /// <summary>Every setting at its default.</summary>
  public static ClientSettings Default { get; } = new(ScriniumClientOptions.DefaultApiBaseUrl, ScriniumClientOptions.DefaultAuthority);
}