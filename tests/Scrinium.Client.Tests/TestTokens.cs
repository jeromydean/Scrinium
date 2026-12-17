using System.Buffers.Text;
using System.Text.Json;

namespace Scrinium.Client.Tests;

/// <summary>Builds unsigned, obviously synthetic JWTs for tests.</summary>
public static class TestTokens
{
  /// <summary>Returns <c>header.payload.signature</c> with the given payload object.</summary>
  public static string Jwt(object payload)
  {
    string header = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new { alg = "none", typ = "JWT" }));
    string body = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload));
    return $"{header}.{body}.test-signature";
  }

  /// <summary>An ID token whose <c>preferred_username</c> is <paramref name="userName"/>.</summary>
  public static string IdToken(string userName) => Jwt(new Dictionary<string, string> { ["preferred_username"] = userName, ["sub"] = "test-subject" });
}