using System.Globalization;
using Scrinium.Client.Api;
using Scrinium.Client.Inspecting;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Processing;

/// <summary>The Processing screen's words for an upload (UI-20). English, like the rest of the app.</summary>
public static class UploadText
{
  /// <summary>The status of a finished upload that is searchable.</summary>
  public const string Searchable = "Searchable";

  /// <summary>The status of a finished upload that waits for the search index.</summary>
  public const string Indexing = "Waiting for the search index";

  /// <summary>The status of a failed upload whose reason the API did not give.</summary>
  public const string Failed = "Processing failed";

  /// <summary>The status of an upload being processed whose stage is not known.</summary>
  public const string Waiting = "Waiting";

  /// <summary>The status of a file still being sent.</summary>
  public const string Sending = "Uploading";

  /// <summary>The timeline's line for the receipt.</summary>
  public const string Received = "Received and stored";

  /// <summary>The timeline's line for a retry the user asked for.</summary>
  public const string Restarted = "Retried";

  private const string TimeFormat = "HH:mm:ss";
  private const string DateTimeFormat = "d MMM yyyy HH:mm";

  /// <summary>"You" or "Someone else".</summary>
  public static string UploadedBy(string uploadedBy) =>
    string.Equals(uploadedBy, UploadEntry.You, StringComparison.OrdinalIgnoreCase) ? "You" : "Someone else";

  /// <summary>
  /// The row's status: what the upload is doing ("Reading text (OCR)"), "Searchable", "Waiting for the
  /// search index", or the failure's reason.
  /// </summary>
  public static string Status(UploadEntry entry)
  {
    ArgumentNullException.ThrowIfNull(entry);
    return entry.State switch
    {
      UploadEntry.ReadyState => entry.Indexed ? Searchable : Indexing,
      UploadEntry.FailedState => string.IsNullOrWhiteSpace(entry.Error) ? Failed : entry.Error,
      _ => Step(entry.Stage),
    };
  }

  /// <summary>What a stage does, e.g. "Reading text (OCR)" for "OCR"; <see cref="Waiting"/> for none.</summary>
  public static string Step(string? stage) => stage switch
  {
    "Convert" => "Converting to PDF",
    "Split" => "Splitting into pages",
    "Text" => "Reading the text layer",
    "Barcodes" => "Reading barcodes",
    "OCR" => "Reading text (OCR)",
    "Attach" => "Adding to the document",
    _ => Waiting,
  };

  /// <summary>A stage chip's text: its name, with the pages done while it is the active one ("OCR 14/38").</summary>
  public static string Chip(UploadStage stage, UploadProgress? progress)
  {
    ArgumentNullException.ThrowIfNull(stage);
    return stage.State == "active" && progress is { Total: > 0 }
      ? string.Create(CultureInfo.InvariantCulture, $"{stage.Name} {progress.Done}/{progress.Total}")
      : stage.Name;
  }

  /// <summary>"OCR: 14 of 38 pages" while a stage reports pages; <c>null</c> otherwise.</summary>
  public static string? Progress(UploadEntry entry)
  {
    ArgumentNullException.ThrowIfNull(entry);
    return entry is { State: UploadEntry.ProcessingState, Progress: { Total: > 0 } progress }
      ? string.Create(CultureInfo.InvariantCulture, $"{entry.Stage ?? "Processing"}: {progress.Done} of {progress.Total} pages")
      : null;
  }

  /// <summary>"48.2 MB · 38 pages · uploaded by you, 22 Dec 2026 14:06"; unknown parts are left out.</summary>
  public static string Summary(UploadEntry entry, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(entry);
    ArgumentNullException.ThrowIfNull(zone);
    List<string> parts = [InspectorFormat.Size(entry.SizeBytes)];
    if (entry.PageCount is int pages)
    {
      parts.Add(pages == 1 ? "1 page" : string.Create(CultureInfo.InvariantCulture, $"{pages} pages"));
    }

    if (entry.DocumentNumber is long number)
    {
      parts.Add(string.Create(CultureInfo.InvariantCulture, $"document {number}"));
    }

    string when = TimeZoneInfo.ConvertTime(entry.UploadedAt, zone).ToString(DateTimeFormat, CultureInfo.InvariantCulture);
    parts.Add($"uploaded by {UploadedBy(entry.UploadedBy).ToLowerInvariant()}, {when}");
    return string.Join(" · ", parts);
  }

  /// <summary>The type badge, e.g. "PDF"; "FILE" for a type the app does not know.</summary>
  public static string TypeLabel(string? contentType) => SearchResultItem.FileTypeLabel(contentType) ?? "FILE";

  /// <summary>A timeline event's line, e.g. "Split: 38 pages" or "Failed at OCR: The file is damaged.".</summary>
  public static string Event(UploadEvent uploadEvent)
  {
    ArgumentNullException.ThrowIfNull(uploadEvent);
    string? detail = string.IsNullOrWhiteSpace(uploadEvent.Detail) ? null : uploadEvent.Detail.Trim();
    string stage = uploadEvent.Stage ?? "Processing";
    return uploadEvent.Kind switch
    {
      UploadEvent.ReceivedKind => Received,
      UploadEvent.StageFinishedKind => detail is null ? $"{stage} done" : $"{stage}: {detail}",
      UploadEvent.RetryScheduledKind => detail is null ? $"{stage} failed; trying again" : $"{stage}: {detail}",
      UploadEvent.FailedKind => detail is null ? $"Failed at {stage}" : $"Failed at {stage}: {detail}",
      UploadEvent.RestartedKind => Restarted,
      UploadEvent.LeaseLostKind => detail is null ? $"{stage}: picked up again" : $"{stage}: {detail}",
      _ => detail ?? stage,
    };
  }

  /// <summary>A timeline time, "14:06:02" in <paramref name="zone"/>.</summary>
  public static string Time(DateTimeOffset at, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(zone);
    return TimeZoneInfo.ConvertTime(at, zone).ToString(TimeFormat, CultureInfo.InvariantCulture);
  }

  /// <summary>A tab's label, "In progress  7".</summary>
  public static string Tab(UploadListFilter filter, int count)
  {
    string name = filter switch
    {
      UploadListFilter.All => "All",
      UploadListFilter.InProgress => "In progress",
      UploadListFilter.Failed => "Failed",
      UploadListFilter.Mine => "Mine",
      _ => throw new ArgumentOutOfRangeException(nameof(filter), filter, "Unknown upload filter."),
    };
    return string.Create(CultureInfo.InvariantCulture, $"{name}  {count:N0}");
  }
}