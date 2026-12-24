namespace Scrinium.Client;

/// <summary>The IANA id of a time zone, which the API's <c>tz</c> parameter takes (SEARCH-6, ADMIN-1).</summary>
public static class IanaTimeZone
{
  /// <summary>The IANA id of <paramref name="zone"/>: its own id when it has one, a Windows id converted, or <c>null</c> when there is none.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="zone"/> is null.</exception>
  public static string? IdOf(TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(zone);
    if (zone.HasIanaId)
    {
      return zone.Id;
    }

    return TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out string? iana) ? iana : null;
  }

  /// <summary>Whether <paramref name="ianaId"/> is UTC (<c>UTC</c>, <c>Etc/UTC</c> and the like).</summary>
  public static bool IsUtc(string ianaId) =>
    ianaId is "UTC" or "Etc/UTC" or "Etc/UCT" or "Etc/Universal" or "Etc/Zulu" or "Universal" or "Zulu";
}