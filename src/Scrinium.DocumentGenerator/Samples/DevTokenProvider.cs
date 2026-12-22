using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// The dev users' tokens for the seeder. A token with a refresh token is renewed at Keycloak's token endpoint
/// (client <c>scrinium-dev</c>) shortly before the expiry its JWT states; a token without one is used as it is.
/// </summary>
public sealed class DevTokenProvider : ISeedTokenSource, IDisposable
{
  /// <summary>The dev realm's public client.</summary>
  public const string ClientId = "scrinium-dev";

  /// <summary>How long before its expiry a token is renewed.</summary>
  public static readonly TimeSpan RefreshMargin = TimeSpan.FromSeconds(60);

  private readonly HttpClient _http;
  private readonly Uri _tokenUrl;
  private readonly TimeProvider _time;
  private readonly Dictionary<SampleUploader, Entry> _entries;
  private readonly SemaphoreSlim _lock = new(1, 1);

  /// <summary>Creates the provider.</summary>
  /// <param name="http">The client for the token endpoint.</param>
  /// <param name="tokenUrl">Keycloak's token endpoint.</param>
  /// <param name="time">The clock that decides when a token is due.</param>
  /// <param name="credentials">Each dev user's tokens.</param>
  public DevTokenProvider(HttpClient http, Uri tokenUrl, TimeProvider time, IReadOnlyDictionary<SampleUploader, DevCredential> credentials)
  {
    ArgumentNullException.ThrowIfNull(http);
    ArgumentNullException.ThrowIfNull(tokenUrl);
    ArgumentNullException.ThrowIfNull(time);
    ArgumentNullException.ThrowIfNull(credentials);
    _http = http;
    _tokenUrl = tokenUrl;
    _time = time;
    _entries = credentials.ToDictionary(p => p.Key, p => new Entry(p.Value.AccessToken, p.Value.RefreshToken, ExpiresAt(p.Value.AccessToken)));
  }

  /// <inheritdoc />
  public async Task<string> GetTokenAsync(SampleUploader uploader, CancellationToken cancellationToken)
  {
    await _lock.WaitAsync(cancellationToken);
    try
    {
      if (!_entries.TryGetValue(uploader, out Entry? entry))
      {
        throw new InvalidOperationException("There is no token for the " + uploader + " dev user.");
      }

      if (entry.RefreshToken is not null && entry.ExpiresAt is { } expires && _time.GetUtcNow() >= expires - RefreshMargin)
      {
        entry = await RefreshAsync(entry.RefreshToken, cancellationToken);
        _entries[uploader] = entry;
      }

      return entry.AccessToken;
    }
    finally
    {
      _lock.Release();
    }
  }

  /// <summary>The expiry a JWT states in its <c>exp</c> claim, or <c>null</c> when it can't be read.</summary>
  public static DateTimeOffset? ExpiresAt(string jwt)
  {
    ArgumentNullException.ThrowIfNull(jwt);
    string[] parts = jwt.Split('.');
    if (parts.Length < 2)
    {
      return null;
    }

    try
    {
      string payload = parts[1].Replace('-', '+').Replace('_', '/');
      payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
      using (JsonDocument document = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload))))
      {
        return document.RootElement.TryGetProperty("exp", out JsonElement exp) && exp.TryGetInt64(out long seconds)
          ? DateTimeOffset.FromUnixTimeSeconds(seconds)
          : null;
      }
    }
    catch (FormatException)
    {
      return null;
    }
    catch (JsonException)
    {
      return null;
    }
  }

  /// <inheritdoc />
  public void Dispose() => _lock.Dispose();

  private async Task<Entry> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
  {
    using (FormUrlEncodedContent form = new(
      [
        new KeyValuePair<string, string>("grant_type", "refresh_token"),
        new KeyValuePair<string, string>("client_id", ClientId),
        new KeyValuePair<string, string>("refresh_token", refreshToken),
      ]))
    using (HttpResponseMessage response = await _http.PostAsync(_tokenUrl, form, cancellationToken))
    {
      if (!response.IsSuccessStatusCode)
      {
        throw new InvalidOperationException("Keycloak refused to renew a dev token (" + (int)response.StatusCode + "). Get new tokens and run again to resume.");
      }

      TokenResponse tokens = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken)
        ?? throw new InvalidOperationException("Keycloak's token response was empty.");
      return new Entry(tokens.AccessToken, tokens.RefreshToken ?? refreshToken, ExpiresAt(tokens.AccessToken));
    }
  }

  private sealed record Entry(string AccessToken, string? RefreshToken, DateTimeOffset? ExpiresAt);

  private sealed record TokenResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string? RefreshToken);
}