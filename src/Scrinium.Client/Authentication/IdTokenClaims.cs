using System.Buffers.Text;
using System.Text.Json;

namespace Scrinium.Client.Authentication;

/// <summary>
/// Reads claims from an ID token's payload for display only. The signature is not checked, so the
/// values must never decide access; the API validates the access token on every call.
/// </summary>
public static class IdTokenClaims
{
  private const string PreferredUsernameClaim = "preferred_username";

  /// <summary>Returns the <c>preferred_username</c> claim, or <c>null</c> when it is missing or the token is malformed.</summary>
  /// <param name="idToken">A JWT (<c>header.payload.signature</c>), or <c>null</c>.</param>
  public static string? ReadPreferredUsername(string? idToken)
  {
    if (string.IsNullOrWhiteSpace(idToken))
    {
      return null;
    }

    string[] parts = idToken.Split('.');
    if (parts.Length != 3)
    {
      return null;
    }

    try
    {
      byte[] payload = Base64Url.DecodeFromChars(parts[1]);
      using (JsonDocument document = JsonDocument.Parse(payload))
      {
        return document.RootElement.ValueKind == JsonValueKind.Object
          && document.RootElement.TryGetProperty(PreferredUsernameClaim, out JsonElement claim)
          && claim.ValueKind == JsonValueKind.String
          ? claim.GetString()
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
}