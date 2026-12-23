using System.Globalization;

namespace Scrinium.Client.Status;

/// <summary>
/// The status bar's session timer (UI-29, decided with the user 2026-12-22): how long until the session ends
/// if the app isn't used, e.g. "Session ends in 1 h 52 min if idle". Whole minutes, rounded down.
/// </summary>
public static class SessionTimeText
{
  /// <summary>Shown in the last minute.</summary>
  public const string UnderAMinute = "Session ends in under a minute if idle";

  /// <summary>Returns the text, or <c>null</c> when the end is unknown or has passed (nothing is shown).</summary>
  /// <param name="endsAt">When the session ends if unused, or <c>null</c>.</param>
  /// <param name="now">The current time.</param>
  public static string? For(DateTimeOffset? endsAt, DateTimeOffset now)
  {
    if (endsAt is not { } end || end <= now)
    {
      return null;
    }

    long minutes = (long)(end - now).TotalMinutes;
    if (minutes < 1)
    {
      return UnderAMinute;
    }

    long hours = minutes / 60;
    long rest = minutes % 60;
    string span = (hours, rest) switch
    {
      (0, _) => string.Create(CultureInfo.InvariantCulture, $"{rest} min"),
      (_, 0) => string.Create(CultureInfo.InvariantCulture, $"{hours} h"),
      _ => string.Create(CultureInfo.InvariantCulture, $"{hours} h {rest} min"),
    };
    return "Session ends in " + span + " if idle";
  }
}