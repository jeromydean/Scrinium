using System.Globalization;
using Scrinium.Client.Api;
using Scrinium.Client.Processing;

namespace Scrinium.Client.Home;

/// <summary>Home's words (UI-23a).</summary>
public static class HomeText
{
  /// <summary>Shown for a part that couldn't be loaded.</summary>
  public const string LoadFailed = "Couldn't load this.";

  /// <summary>A figure's value while it is unknown.</summary>
  public const string NoValue = "\u2013";

  /// <summary>The chart's text when the user can see no document at all.</summary>
  public const string NoDocuments = "No documents yet";

  /// <summary>The chart's text when every document is older than the chart.</summary>
  public const string NoRecentDocuments = "No documents were added in the last 26 weeks";

  /// <summary>"Good morning, Alex": morning from 5, afternoon from 12, evening from 18 o'clock.</summary>
  /// <param name="hour">The hour in the user's time zone.</param>
  /// <param name="name">The user's name, or <c>null</c>.</param>
  public static string Greeting(int hour, string? name)
  {
    string greeting = hour switch
    {
      >= 5 and < 12 => "Good morning",
      >= 12 and < 18 => "Good afternoon",
      _ => "Good evening",
    };
    return string.IsNullOrWhiteSpace(name) ? greeting : greeting + ", " + name;
  }

  /// <summary>What an upload is doing, beside its name: "OCR 14 / 38" with pages counted, otherwise the step.</summary>
  public static string Stage(UploadEntry entry)
  {
    ArgumentNullException.ThrowIfNull(entry);
    return entry is { State: UploadEntry.ProcessingState, Progress: { Total: > 0 } progress }
      ? string.Create(CultureInfo.InvariantCulture, $"{entry.Stage ?? "Processing"} {progress.Done} / {progress.Total}")
      : UploadText.Status(entry);
  }

  /// <summary>
  /// How far an upload is, 0 to 1: the stages done, with the active stage's pages. For a stage that counts no pages,
  /// half of it.
  /// </summary>
  public static double Fraction(UploadEntry entry)
  {
    ArgumentNullException.ThrowIfNull(entry);
    if (entry.State != UploadEntry.ProcessingState)
    {
      return 1;
    }

    if (entry.Stages.Count == 0)
    {
      return 0;
    }

    double active = entry.Progress is { Total: > 0 } progress ? Math.Clamp((double)progress.Done / progress.Total, 0, 1) : 0.5;
    double done = entry.Stages.Count(s => s.State == "done") + (entry.Stages.Any(s => s.State == "active") ? active : 0);
    return done / entry.Stages.Count;
  }
}