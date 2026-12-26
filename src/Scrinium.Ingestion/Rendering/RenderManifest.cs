using System.Text.Json;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// The <c>manifest.json</c> the <c>render</c> command writes next to its output files: the page count and
/// each rendered file's name, or why the file was rejected.
/// </summary>
/// <param name="Status"><see cref="Rendered"/> or <see cref="Rejected"/>.</param>
/// <param name="Reason">For a rejection, the message for the uploader; otherwise <c>null</c>.</param>
/// <param name="PageCount">The number of pages or frames; 0 for a rejection.</param>
/// <param name="Pages">The rendered pages in ascending order; empty for a rejection.</param>
/// <param name="Straightened">For a <see cref="RenderJob.Straighten"/> job, the copy made; <c>null</c> when the page has no text lines.</param>
/// <param name="Barcodes">For a <see cref="RenderJob.BarcodeTypes"/> job, the barcodes found; <c>null</c> for other jobs.</param>
public sealed record RenderManifest(
  string Status,
  string? Reason,
  int PageCount,
  IReadOnlyList<RenderedPageFiles> Pages,
  StraightenedPageFile? Straightened = null,
  IReadOnlyList<RenderedBarcode>? Barcodes = null)
{
  /// <summary>The status of a file that was rendered.</summary>
  public const string Rendered = "rendered";

  /// <summary>The status of a file that can't be rendered.</summary>
  public const string Rejected = "rejected";

  /// <summary>The manifest's file name in the output directory.</summary>
  public const string FileName = "manifest.json";

  private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

  /// <summary>A manifest for a rejected file.</summary>
  public static RenderManifest ForRejection(string reason) => new(Rejected, reason, 0, []);

  /// <summary>Serializes the manifest.</summary>
  public string ToJson() => JsonSerializer.Serialize(this, Json);

  /// <summary>Reads a manifest.</summary>
  /// <exception cref="FormatException">The text is not a manifest.</exception>
  public static RenderManifest FromJson(string json)
  {
    ArgumentNullException.ThrowIfNull(json);
    try
    {
      RenderManifest? manifest = JsonSerializer.Deserialize<RenderManifest>(json, Json);
      if (manifest is null || manifest.Status is not (Rendered or Rejected) || manifest.Pages is null)
      {
        throw new FormatException("The render manifest has no valid status or pages.");
      }

      return manifest;
    }
    catch (JsonException ex)
    {
      throw new FormatException("The render manifest is not valid JSON: " + ex.Message, ex);
    }
  }
}