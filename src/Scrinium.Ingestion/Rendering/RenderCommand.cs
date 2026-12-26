using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// The processing worker's <c>render &lt;request.json&gt; &lt;output-dir&gt;</c> command, run in a child
/// process by <see cref="OutOfProcessDocumentSplitter"/>: reads the request, renders, writes the files
/// and <see cref="RenderManifest.FileName"/> into the output directory, and returns an exit code from
/// <see cref="RenderExitCodes"/>. A crash or hang in PDFium ends only this process.
/// </summary>
public static class RenderCommand
{
  /// <summary>Runs the command.</summary>
  /// <param name="requestPath">The request file (<see cref="RenderJob"/>).</param>
  /// <param name="outputDirectory">An existing, empty directory for the output.</param>
  /// <param name="error">Where errors are written (the child's standard error, which the parent logs).</param>
  /// <returns>The exit code.</returns>
  public static int Run(string requestPath, string outputDirectory, TextWriter error)
  {
    ArgumentNullException.ThrowIfNull(error);
    if (string.IsNullOrWhiteSpace(requestPath) || string.IsNullOrWhiteSpace(outputDirectory) || !Directory.Exists(outputDirectory))
    {
      error.WriteLine("render: the request file and an existing output directory are required.");
      return RenderExitCodes.BadArguments;
    }

    RenderJob job;
    RenderRequest? request;
    IReadOnlyList<BarcodeType>? barcodeTypes;
    try
    {
      job = RenderJob.FromJson(File.ReadAllText(requestPath));
      barcodeTypes = job.ToBarcodeTypes();
      request = job.Straighten || barcodeTypes is not null ? null : job.ToRequest();
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
    {
      error.WriteLine("render: can't read the request: " + ex.Message);
      return RenderExitCodes.BadArguments;
    }

    string manifestPath = Path.Combine(outputDirectory, RenderManifest.FileName);
    try
    {
      byte[] source = File.ReadAllBytes(job.SourcePath);
      RenderManifest manifest = (barcodeTypes, request) switch
      {
        (not null, _) => BarcodeReader.Run(source, job.SourceIndexes ?? [], barcodeTypes),
        (_, not null) => DocumentRenderer.Render(source, request, outputDirectory),
        _ => PageStraightener.Run(source, outputDirectory),
      };
      File.WriteAllText(manifestPath, manifest.ToJson());
      return RenderExitCodes.Rendered;
    }
    catch (IngestionRejectedException ex)
    {
      File.WriteAllText(manifestPath, RenderManifest.ForRejection(ex.Message).ToJson());
      error.WriteLine("render: rejected: " + ex.Message + (ex.InnerException is null ? string.Empty : " (" + ex.InnerException.GetType().Name + ": " + ex.InnerException.Message + ")"));
      return RenderExitCodes.Rejected;
    }
    catch (Exception ex)
    {
      // Logged through standard error, which the parent records; the parent retries the stage. No file name: the
      // end of standard error becomes the job's error, which admins see (ADMIN-1); the parent logs the name itself.
      error.WriteLine("render: failed: " + ex);
      return RenderExitCodes.Failed;
    }
  }
}