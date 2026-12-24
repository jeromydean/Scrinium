using System.Diagnostics.CodeAnalysis;

namespace Scrinium.API.Endpoints;

/// <summary>
/// The <c>tz</c> query parameter (ADMIN-1's stats, SEARCH-6's search and facets): an IANA time zone, UTC when left
/// out, so days are the caller's days. A Windows id with an IANA equivalent is accepted and sent on as that IANA id.
/// </summary>
public static class TimeZoneParameter
{
  /// <summary>The answer when <c>tz</c> isn't a time zone.</summary>
  public const string BadTimeZoneDetail = "tz must be an IANA time zone, such as Europe/Berlin.";

  /// <summary>The id of UTC, used when <c>tz</c> is left out.</summary>
  public const string UtcId = "UTC";

  /// <summary>The time zone named <paramref name="tz"/> (UTC when blank), or <c>null</c> when there is none with an IANA id.</summary>
  public static TimeZoneInfo? ZoneOf(string? tz) => TryParse(tz, out TimeZoneInfo? zone, out _) ? zone : null;

  /// <summary>
  /// Reads <paramref name="tz"/>: UTC when blank; otherwise a system time zone with an IANA id, or a Windows id that
  /// converts to one.
  /// </summary>
  /// <param name="tz">The parameter's value.</param>
  /// <param name="zone">The time zone, when known.</param>
  /// <param name="ianaId">Its IANA id (<see cref="UtcId"/> for UTC), when known.</param>
  /// <returns><c>false</c> when <paramref name="tz"/> names no time zone with an IANA id.</returns>
  public static bool TryParse(string? tz, [NotNullWhen(true)] out TimeZoneInfo? zone, [NotNullWhen(true)] out string? ianaId)
  {
    zone = null;
    ianaId = null;
    if (string.IsNullOrWhiteSpace(tz))
    {
      zone = TimeZoneInfo.Utc;
      ianaId = UtcId;
      return true;
    }

    if (!TimeZoneInfo.TryFindSystemTimeZoneById(tz.Trim(), out TimeZoneInfo? found))
    {
      return false;
    }

    if (found.HasIanaId)
    {
      zone = found;
      ianaId = found.Id;
      return true;
    }

    if (TimeZoneInfo.TryConvertWindowsIdToIanaId(found.Id, out string? converted))
    {
      zone = found;
      ianaId = converted;
      return true;
    }

    return false;
  }
}