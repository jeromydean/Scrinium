using System.Text.Json;
using Scrinium.Core.Models;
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

  /// <summary>Creates a payload from any record, serialized with web defaults (camelCase names).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
  public static string For<T>(T value)
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(value);
    return JsonSerializer.Serialize(value, SerializerOptions);
  }

  /// <summary>Reads a payload created by <see cref="For{T}"/>.</summary>
  /// <param name="payload">The JSON payload.</param>
  /// <param name="value">The value, or <c>null</c> when the payload is blank or not valid JSON for it.</param>
  /// <returns><c>true</c> when the payload was read.</returns>
  public static bool TryRead<T>(string? payload, out T? value)
    where T : class
  {
    value = null;
    if (string.IsNullOrWhiteSpace(payload))
    {
      return false;
    }

    try
    {
      value = JsonSerializer.Deserialize<T>(payload, SerializerOptions);
      return value is not null;
    }
    catch (JsonException)
    {
      return false;
    }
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

  /// <summary>
  /// Creates a sheet event payload, <c>{"id":"...","bundleId":"..."}</c>. <paramref name="bundleId"/> is
  /// the bundle whose index document may hold the sheet now: for a new sheet its own bundle, for a move
  /// the bundle it left, for a removal the bundle it was in. The indexer deletes that document when the
  /// sheet is no longer there.
  /// </summary>
  /// <exception cref="ArgumentNullException">An id is null.</exception>
  public static string ForSheet(Identity sheetId, Identity bundleId)
  {
    ArgumentNullException.ThrowIfNull(sheetId);
    ArgumentNullException.ThrowIfNull(bundleId);
    return JsonSerializer.Serialize(new SheetPayload(sheetId.Value, bundleId.Value), SerializerOptions);
  }

  /// <summary>Reads a payload created by <see cref="ForSheet"/>.</summary>
  /// <param name="payload">The JSON payload.</param>
  /// <param name="key">The sheet and the bundle its document may be filed under, or <c>null</c> when the payload is invalid.</param>
  /// <returns><c>true</c> when the payload held a non-empty sheet id and bundle id.</returns>
  public static bool TryReadSheet(string? payload, out SheetDocumentKey? key)
  {
    key = null;
    if (string.IsNullOrWhiteSpace(payload))
    {
      return false;
    }

    try
    {
      SheetPayload? parsed = JsonSerializer.Deserialize<SheetPayload>(payload, SerializerOptions);
      if (parsed is null || parsed.Id == Guid.Empty || parsed.BundleId == Guid.Empty)
      {
        return false;
      }

      key = new SheetDocumentKey(new Identity(parsed.BundleId), new Identity(parsed.Id));
      return true;
    }
    catch (JsonException)
    {
      return false;
    }
  }

  private sealed record EntityPayload(Guid Id);

  private sealed record SheetPayload(Guid Id, Guid BundleId);
}