using System.Text.Json;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Outbox;

/// <summary>
/// Builds and reads outbox message payloads. Payloads are always produced by a JSON
/// serializer so that user-supplied values can never break the payload structure.
/// </summary>
public static class OutboxPayload
{
  private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

  /// <summary>Creates a payload that identifies a single entity, e.g. <c>{"id":"..."}</c>.</summary>
  /// <param name="id">The entity identity.</param>
  /// <returns>The JSON payload.</returns>
  public static string ForEntity(Identity id)
  {
    ArgumentNullException.ThrowIfNull(id);
    return JsonSerializer.Serialize(new EntityPayload(id.Value), SerializerOptions);
  }

  /// <summary>Reads the entity identity from a payload created by <see cref="ForEntity"/>.</summary>
  /// <param name="payload">The JSON payload.</param>
  /// <param name="id">The parsed identity, or <c>null</c> when the payload is invalid.</param>
  /// <returns><c>true</c> when the payload contained a valid, non-empty id.</returns>
  public static bool TryReadEntityId(string? payload, out Identity? id)
  {
    id = null;
    if (string.IsNullOrWhiteSpace(payload))
    {
      return false;
    }

    try
    {
      EntityPayload? parsed = JsonSerializer.Deserialize<EntityPayload>(payload, SerializerOptions);
      if (parsed is null || parsed.Id == Guid.Empty)
      {
        return false;
      }

      id = new Identity(parsed.Id);
      return true;
    }
    catch (JsonException)
    {
      return false;
    }
  }

  private sealed record EntityPayload(Guid Id);
}