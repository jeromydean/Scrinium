using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests.Rendering;

/// <summary>
/// A render runner for the splitter tests. By default it runs the real <see cref="RenderCommand"/> in
/// this process; a script replaces that to fake exit codes, odd manifests or a hang.
/// </summary>
internal sealed class ScriptedRenderRunner : IRenderProcessRunner
{
  private readonly Func<string, string, CancellationToken, Task<RenderProcessResult>> _script;

  public ScriptedRenderRunner(Func<string, string, CancellationToken, Task<RenderProcessResult>>? script = null)
  {
    _script = script ?? InProcess;
  }

  /// <summary>The output directories it was given.</summary>
  public List<string> OutputDirectories { get; } = new();

  public Task<RenderProcessResult> RunAsync(string requestPath, string outputDirectory, CancellationToken ct)
  {
    OutputDirectories.Add(outputDirectory);
    return _script(requestPath, outputDirectory, ct);
  }

  /// <summary>Writes a manifest and returns <paramref name="exitCode"/>.</summary>
  public static ScriptedRenderRunner Writing(RenderManifest manifest, int exitCode = RenderExitCodes.Rendered, params string[] files) =>
    new((_, output, _) =>
    {
      foreach (string file in files)
      {
        File.WriteAllBytes(Path.Combine(output, file), [1, 2, 3]);
      }

      File.WriteAllText(Path.Combine(output, RenderManifest.FileName), manifest.ToJson());
      return Task.FromResult(new RenderProcessResult(exitCode, string.Empty));
    });

  private static Task<RenderProcessResult> InProcess(string requestPath, string outputDirectory, CancellationToken ct)
  {
    StringWriter error = new();
    int exitCode = RenderCommand.Run(requestPath, outputDirectory, error);
    return Task.FromResult(new RenderProcessResult(exitCode, error.ToString()));
  }
}