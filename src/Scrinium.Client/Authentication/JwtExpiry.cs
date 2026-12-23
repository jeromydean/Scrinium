using System.Buffers.Text;
using System.Text.Json;

namespace Scrinium.Client.Authentication;

/// <summary>
/// Reads the <c>exp</c> claim of a JWT for display only (UI-29): Keycloak's refresh token is a JWT whose
/// <c>exp</c> is when the session ends if unused (its idle timeout, capped by the maximum session). The
/// signature is not checked, so the value must never decide access.
/// </summary>
public static class JwtExpiry
{
  /// <summary>Returns the token's expiry, or <c>null</c> when it isn't a JWT or has no numeric <c>exp</c>.</summary>
  /// <param name="token">A JWT (<c>header.payload.signature</c>), an opaque token, or <c>null</c>.</param>
  public static DateTimeOffset? Read(string? token)
  {
    if (string.IsNullOrWhiteSpace(token))
    {
      return null;
    }

    string[] parts = token.Split('.');
    if (parts.Length != 3)
    {
      return null;
    }

    try
    {
      byte[] payload = Base64Url.DecodeFromChars(parts[1]);
      using (JsonDocument document = JsonDocument.Parse(payload))
      {
        if (document.RootElement.ValueKind != JsonValueKind.Object
          || !document.RootElement.TryGetProperty("exp", out JsonElement exp)
          || exp.ValueKind != JsonValueKind.Number
          || !exp.TryGetInt64(out long seconds)
          || seconds < 0
          || seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
          return null;
        }

        return DateTimeOffset.FromUnixTimeSeconds(seconds);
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
}