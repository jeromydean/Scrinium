namespace Scrinium.Ingestion;

/// <summary>Starts the <c>render</c> command in a child process and waits for it. Tests replace it so no process starts.</summary>
public interface IRenderProcessRunner
{
  /// <summary>Runs <c>render &lt;requestPath&gt; &lt;outputDirectory&gt;</c> and waits for it to exit.</summary>
  /// <param name="requestPath">The request file.</param>
  /// <param name="outputDirectory">The directory the command writes into.</param>
  /// <param name="ct">Kills the process (and its children) and stops waiting when cancelled.</param>
  /// <returns>The exit code and what the process wrote to standard error.</returns>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled; the process was killed.</exception>
  Task<RenderProcessResult> RunAsync(string requestPath, string outputDirectory, CancellationToken ct);
}