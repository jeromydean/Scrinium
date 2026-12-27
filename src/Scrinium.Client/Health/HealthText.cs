using System.Globalization;
using Scrinium.Client.Inspecting;

namespace Scrinium.Client.Health;

/// <summary>The words and numbers of the admin pages (ADMIN-1), in one place so they are tested once.</summary>
public static class HealthText
{
  /// <summary>Shown when there is no problem.</summary>
  public const string AllFine = "Everything looks fine";

  /// <summary>The tooltip of the Retry and Remove buttons without <c>system.maintain</c>.</summary>
  public const string NeedsMaintain = "You need the system maintenance permission (System administrator) for this.";

  /// <summary>"since 14:02" today, otherwise "since 21 Dec 14:02", in <paramref name="zone"/>; <c>null</c> without a time.</summary>
  public static string? Since(DateTime? sinceUtc, DateTimeOffset now, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(zone);
    if (sinceUtc is not { } since)
    {
      return null;
    }

    DateTimeOffset local = TimeZoneInfo.ConvertTime(new DateTimeOffset(DateTime.SpecifyKind(since, DateTimeKind.Utc)), zone);
    DateTimeOffset today = TimeZoneInfo.ConvertTime(now, zone);
    string format = local.Date == today.Date ? "HH:mm" : "d MMM HH:mm";
    return "since " + local.ToString(format, CultureInfo.InvariantCulture);
  }

  /// <summary>"Last checked 14:02:31" in <paramref name="zone"/>.</summary>
  public static string CheckedAt(DateTime checkedAtUtc, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(zone);
    DateTimeOffset local = TimeZoneInfo.ConvertTime(new DateTimeOffset(DateTime.SpecifyKind(checkedAtUtc, DateTimeKind.Utc)), zone);
    return "Last checked " + local.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
  }

  /// <summary>How long ago: "just now", "42 s ago", "3 min ago", "2 h ago", "4 days ago".</summary>
  public static string Ago(DateTime utc, DateTimeOffset now)
  {
    TimeSpan age = now.UtcDateTime - DateTime.SpecifyKind(utc, DateTimeKind.Utc);
    if (age < TimeSpan.FromSeconds(2))
    {
      return "just now";
    }

    return For(age) + " ago";
  }

  /// <summary>A length of time: "42 s", "3 min", "2 h", "4 days".</summary>
  public static string For(TimeSpan span)
  {
    if (span < TimeSpan.FromMinutes(1))
    {
      return string.Format(CultureInfo.InvariantCulture, "{0} s", Math.Max(0, (int)span.TotalSeconds));
    }

    if (span < TimeSpan.FromHours(1))
    {
      return string.Format(CultureInfo.InvariantCulture, "{0} min", (int)span.TotalMinutes);
    }

    if (span < TimeSpan.FromDays(2))
    {
      return string.Format(CultureInfo.InvariantCulture, "{0} h", (int)span.TotalHours);
    }

    return string.Format(CultureInfo.InvariantCulture, "{0} days", (int)span.TotalDays);
  }

  /// <summary>A stage's time: "0.8 s", "42 s", "3.5 min", "1.2 h".</summary>
  public static string Seconds(double seconds)
  {
    if (seconds < 10)
    {
      return string.Format(CultureInfo.InvariantCulture, "{0:0.0} s", seconds);
    }

    if (seconds < 60)
    {
      return string.Format(CultureInfo.InvariantCulture, "{0:0} s", seconds);
    }

    return seconds < 3600
      ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} min", seconds / 60)
      : string.Format(CultureInfo.InvariantCulture, "{0:0.0} h", seconds / 3600);
  }

  /// <summary>A size: "2.4 MB".</summary>
  public static string Size(long bytes) => InspectorFormat.Size(bytes);

  /// <summary>A service's name: "API", "Worker", "Processing worker".</summary>
  public static string Service(string service) => service switch
  {
    "api" => "API",
    "worker" => "Worker",
    "processing" => "Processing worker",
    _ => service,
  };

  /// <summary>A stage's name: "convert" becomes "Convert", "ocr" becomes "OCR".</summary>
  public static string Stage(string stage)
  {
    ArgumentNullException.ThrowIfNull(stage);
    if (stage.Equals("ocr", StringComparison.OrdinalIgnoreCase))
    {
      return "OCR";
    }

    return stage.Length == 0 ? stage : char.ToUpperInvariant(stage[0]) + stage[1..].ToLowerInvariant();
  }

  /// <summary>The status bar's badge: "1 problem", "3 problems".</summary>
  public static string Problems(int count) =>
    count == 1 ? "1 problem" : string.Format(CultureInfo.InvariantCulture, "{0} problems", count);

  /// <summary>A number of dead deliveries: "1 delivery", "12 deliveries".</summary>
  public static string Deliveries(int count) =>
    count == 1 ? "1 delivery" : string.Format(CultureInfo.InvariantCulture, "{0} deliveries", count);

  /// <summary>A number of processes: "1 service", "12 services".</summary>
  public static string Services(int count) =>
    count == 1 ? "1 service" : string.Format(CultureInfo.InvariantCulture, "{0} services", count);

  /// <summary>An instance's state: "Running", "Not answering", "Stopped".</summary>
  public static string State(string state) => state switch
  {
    "live" => "Running",
    "silent" => "Not answering",
    _ => "Stopped",
  };

  /// <summary>The button of a problem's fix, or <c>null</c> when there is none.</summary>
  public static string? Action(string action) => action switch
  {
    "start-rebuild" => "Rebuild the index",
    "retry-dead-letters" => "Retry all",
    "open-processing" => "Open failed uploads",
    "open-search-index" => "Open Search index",
    "open-services" => "Show services",
    _ => null,
  };

  /// <summary>The IANA id of <paramref name="zone"/> the API takes, or <c>UTC</c> when it has none.</summary>
  public static string IanaId(TimeZoneInfo zone) => IanaTimeZone.IdOf(zone) ?? "UTC";
}