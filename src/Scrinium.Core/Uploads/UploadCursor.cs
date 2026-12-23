using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Scrinium.Core.Uploads;

/// <summary>
/// Where the next page of an upload list starts. The list is newest first, ties ordered by the database; the
/// next page holds the uploads created at or before <paramref name="CreatedAt"/> after skipping the
/// <paramref name="Skip"/> of them created exactly then that earlier pages returned. Uploads keep their
/// creation time, and new ones are newer, so the pages neither repeat nor miss an upload. Sent to clients
/// as an opaque token (<see cref="Encode"/>).
/// </summary>
/// <param name="CreatedAt">The last item's creation time (UTC).</param>
/// <param name="Skip">How many uploads created exactly at <paramref name="CreatedAt"/> were already returned.</param>
public sealed record UploadCursor(DateTime CreatedAt, int Skip)
{
  /// <summary>The token for this cursor: URL-safe, without padding.</summary>
  public string Encode()
  {
    string text = string.Create(CultureInfo.InvariantCulture, $"{CreatedAt.Ticks}.{Skip}");
    return Base64Url.EncodeToString(Encoding.ASCII.GetBytes(text));
  }

  /// <summary>Reads a token made by <see cref="Encode"/>; <c>false</c> for anything else.</summary>
  public static bool TryDecode(string? token, [NotNullWhen(true)] out UploadCursor? cursor)
  {
    cursor = null;
    if (string.IsNullOrEmpty(token) || token.Length > 64)
    {
      return false;
    }

    byte[] bytes;
    try
    {
      bytes = Base64Url.DecodeFromChars(token);
    }
    catch (FormatException)
    {
      return false;
    }

    string text = Encoding.ASCII.GetString(bytes);
    int dot = text.IndexOf('.', StringComparison.Ordinal);
    if (dot <= 0
      || !long.TryParse(text.AsSpan(0, dot), NumberStyles.None, CultureInfo.InvariantCulture, out long ticks)
      || ticks > DateTime.MaxValue.Ticks
      || !int.TryParse(text.AsSpan(dot + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int skip)
      || skip < 1)
    {
      return false;
    }

    cursor = new UploadCursor(new DateTime(ticks, DateTimeKind.Utc), skip);
    return true;
  }
}