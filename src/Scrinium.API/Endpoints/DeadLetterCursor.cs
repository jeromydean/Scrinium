using System.Buffers.Text;
using System.Text.Json;
using Scrinium.Core.Health;

namespace Scrinium.API.Endpoints;

/// <summary>Where a page of dead letters ended (ADMIN-1): the last one's event time, id and consumer, as an opaque string.</summary>
/// <param name="CreatedAt">The last item's event time (UTC).</param>
/// <param name="MessageId">The last item's event id.</param>
/// <param name="Consumer">The last item's consumer.</param>
public sealed record DeadLetterCursor(DateTime CreatedAt, Guid MessageId, string Consumer)
{
  private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

  /// <summary>The cursor after <paramref name="deadLetter"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="deadLetter"/> is null.</exception>
  public static DeadLetterCursor After(DeadLetter deadLetter)
  {
    ArgumentNullException.ThrowIfNull(deadLetter);
    return new DeadLetterCursor(deadLetter.CreatedAt, deadLetter.MessageId.Value, deadLetter.Consumer);
  }

  /// <summary>Reads a cursor written by <see cref="Encode"/>; <c>false</c> when it can't be read.</summary>
  public static bool TryDecode(string? text, out DeadLetterCursor? cursor)
  {
    cursor = null;
    if (string.IsNullOrWhiteSpace(text))
    {
      return false;
    }

    try
    {
      cursor = JsonSerializer.Deserialize<DeadLetterCursor>(Base64Url.DecodeFromChars(text), Options);
      return cursor is { Consumer.Length: > 0 };
    }
    catch (Exception ex) when (ex is FormatException or JsonException)
    {
      return false;
    }
  }

  /// <summary>The cursor as a URL-safe string.</summary>
  public string Encode() => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(this, Options));

  /// <summary><c>true</c> when <paramref name="deadLetter"/> comes after this cursor in the list's order (time, id, consumer).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="deadLetter"/> is null.</exception>
  public bool IsBefore(DeadLetter deadLetter)
  {
    ArgumentNullException.ThrowIfNull(deadLetter);
    int byTime = deadLetter.CreatedAt.CompareTo(CreatedAt);
    if (byTime != 0)
    {
      return byTime > 0;
    }

    int byId = deadLetter.MessageId.Value.CompareTo(MessageId);
    return byId != 0 ? byId > 0 : string.CompareOrdinal(deadLetter.Consumer, Consumer) > 0;
  }
}