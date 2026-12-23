using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace Scrinium.Client;

/// <summary>
/// Reads the client's settings from configuration: the <c>Scrinium</c> section of <c>appsettings.json</c> next to the
/// app. Every key is optional and falls back to its default; the command line (<see cref="ClientArguments"/>) overrides
/// what this returns.
/// </summary>
/// <example>
/// <code>
/// { "Scrinium": { "ApiBaseUrl": "https://scrinium.example/", "UserGuideUrl": "https://docs.example/scrinium" } }
/// </code>
/// </example>
public static class ClientConfiguration
{
  /// <summary>The file read next to the app.</summary>
  public const string FileName = "appsettings.json";

  /// <summary>The section the settings are in.</summary>
  public const string SectionName = "Scrinium";

  /// <summary>Returns the settings in <paramref name="configuration"/>'s <see cref="SectionName"/> section.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="configuration"/> is null.</exception>
  /// <exception cref="ArgumentException">A URL isn't an absolute http or https URL, or <c>HidePlanned</c> isn't <c>true</c> or <c>false</c>.</exception>
  public static ClientSettings Read(IConfiguration configuration)
  {
    ArgumentNullException.ThrowIfNull(configuration);
    IConfigurationSection section = configuration.GetSection(SectionName);

    return new ClientSettings(
      Value(section, nameof(ClientSettings.ApiBaseUrl)) is string api ? ClientUrls.ApiBase(api, nameof(configuration)) : ScriniumClientOptions.DefaultApiBaseUrl,
      Value(section, nameof(ClientSettings.Authority)) is string authority ? ClientUrls.AbsoluteHttp(authority, nameof(configuration)) : ScriniumClientOptions.DefaultAuthority,
      Value(section, nameof(ClientSettings.HidePlanned)) is string hide && ParseBool(hide, nameof(ClientSettings.HidePlanned)),
      Value(section, nameof(ClientSettings.UserGuideUrl)) is string guide ? ClientUrls.AbsoluteHttp(guide, nameof(configuration)) : null);
  }

  private static string? Value(IConfigurationSection section, string key) =>
    string.IsNullOrWhiteSpace(section[key]) ? null : section[key];

  private static bool ParseBool(string value, string key) =>
    bool.TryParse(value, out bool result)
      ? result
      : throw new ArgumentException(string.Format(CultureInfo.InvariantCulture, "{0}:{1} must be true or false, not '{2}'.", SectionName, key, value), nameof(value));
}