namespace Scrinium.Client;

/// <summary>Settings of the Scrinium client.</summary>
public sealed class ScriniumClientOptions
{
  /// <summary>The API address of the <c>http</c> launch profile, used when none is given.</summary>
  public static readonly Uri DefaultApiBaseUrl = new("http://localhost:5233/");

  /// <summary>The API's base address; always ends with <c>/</c>.</summary>
  public Uri ApiBaseUrl { get; set; } = DefaultApiBaseUrl;
}