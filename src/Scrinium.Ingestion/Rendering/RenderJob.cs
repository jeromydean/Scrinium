using System.Text.Json;
using Scrinium.Core.Ingestion;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// The request file (<c>request.json</c>) the processing worker writes for the <c>render</c> command:
/// where the source file is and what to render.
/// </summary>
/// <param name="SourcePath">The absolute path of the source file.</param>
/// <param name="FileName">The uploaded file's name, for messages.</param>
/// <param name="SourceIndexes">The 0-based pages to render, or <c>null</c> for every page.</param>
/// <param name="Kinds">The kinds to render, as <see cref="RenditionKeys.KindNames"/>.</param>
/// <param name="Straighten">
/// <c>true</c> to make a straightened copy of a one-page PDF for OCR (ING-10) instead of renditions. It is not a
/// <see cref="RenditionKind"/>, because those can be asked for through the API and are stored.
/// </param>
public sealed record RenderJob(string SourcePath, string FileName, IReadOnlyList<int>? SourceIndexes, IReadOnlyList<string> Kinds, bool Straighten = false)
{
  private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

  /// <summary>Makes the job for a request.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static RenderJob For(string sourcePath, string fileName, RenderRequest request)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
    ArgumentNullException.ThrowIfNull(fileName);
    ArgumentNullException.ThrowIfNull(request);
    return new RenderJob(sourcePath, fileName, request.SourceIndexes, request.Kinds.Select(KindName).ToList());
  }

  /// <summary>Makes the job that straightens a one-page PDF.</summary>
  /// <exception cref="ArgumentException"><paramref name="sourcePath"/> is blank.</exception>
  public static RenderJob ForStraightening(string sourcePath)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
    return new RenderJob(sourcePath, string.Empty, null, [], Straighten: true);
  }

  /// <summary>The request this job describes.</summary>
  /// <exception cref="FormatException">A kind is unknown, an index is negative, or the job asks for nothing.</exception>
  public RenderRequest ToRequest()
  {
    List<RenditionKind> kinds = [];
    foreach (string name in Kinds ?? [])
    {
      kinds.Add(RenditionKeys.TryParseKind(name, out RenditionKind kind) ? kind : throw new FormatException($"Unknown rendition kind '{name}'."));
    }

    try
    {
      return new RenderRequest(SourceIndexes, kinds);
    }
    catch (ArgumentException ex)
    {
      throw new FormatException(ex.Message, ex);
    }
  }

  /// <summary>Serializes the job.</summary>
  public string ToJson() => JsonSerializer.Serialize(this, Json);

  /// <summary>Reads a job.</summary>
  /// <exception cref="FormatException">The text is not a job.</exception>
  public static RenderJob FromJson(string json)
  {
    ArgumentNullException.ThrowIfNull(json);
    try
    {
      RenderJob? job = JsonSerializer.Deserialize<RenderJob>(json, Json);
      if (job is null || string.IsNullOrWhiteSpace(job.SourcePath) || job.Kinds is null)
      {
        throw new FormatException("The render request has no source path or kinds.");
      }

      return job;
    }
    catch (JsonException ex)
    {
      throw new FormatException("The render request is not valid JSON: " + ex.Message, ex);
    }
  }

  /// <summary>The name a kind has in jobs and manifests (the key suffix: <c>thumbnail</c>, <c>page</c>, <c>preview</c>).</summary>
  public static string KindName(RenditionKind kind) => kind switch
  {
    RenditionKind.Thumbnail => "thumbnail",
    RenditionKind.Page => "page",
    RenditionKind.Preview => "preview",
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown rendition kind."),
  };
}