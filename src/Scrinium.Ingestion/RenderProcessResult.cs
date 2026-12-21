namespace Scrinium.Ingestion;

/// <summary>How a <c>render</c> child process ended.</summary>
/// <param name="ExitCode">The exit code (see <see cref="Rendering.RenderExitCodes"/>).</param>
/// <param name="StandardError">What it wrote to standard error, cut to <see cref="MaxErrorLength"/> characters.</param>
public sealed record RenderProcessResult(int ExitCode, string StandardError)
{
  /// <summary>The most standard error kept.</summary>
  public const int MaxErrorLength = 4000;
}