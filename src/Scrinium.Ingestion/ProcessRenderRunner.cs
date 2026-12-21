using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Scrinium.Ingestion;

/// <summary>Runs the <c>render</c> command as a child process of the processing worker's own executable.</summary>
public sealed class ProcessRenderRunner : IRenderProcessRunner
{
  /// <summary>The command name the processing worker's command line knows.</summary>
  public const string RenderCommandName = "render";

  private readonly RenderCommandLine _commandLine;

  /// <summary>Creates the runner.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="commandLine"/> is null.</exception>
  public ProcessRenderRunner(RenderCommandLine commandLine)
  {
    ArgumentNullException.ThrowIfNull(commandLine);
    _commandLine = commandLine;
  }

  /// <inheritdoc />
  public async Task<RenderProcessResult> RunAsync(string requestPath, string outputDirectory, CancellationToken ct)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(requestPath);
    ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);

    ProcessStartInfo start = new(_commandLine.FileName)
    {
      UseShellExecute = false,
      CreateNoWindow = true,
      RedirectStandardError = true,
      RedirectStandardOutput = true,
    };
    foreach (string argument in _commandLine.LeadingArguments)
    {
      start.ArgumentList.Add(argument);
    }

    start.ArgumentList.Add(RenderCommandName);
    start.ArgumentList.Add(requestPath);
    start.ArgumentList.Add(outputDirectory);

    using (Process process = Process.Start(start) ?? throw new RenderFailedException("The render process did not start."))
    {
      Task<string> standardError = ReadLimitedAsync(process.StandardError);
      Task<string> standardOutput = ReadLimitedAsync(process.StandardOutput);
      try
      {
        await process.WaitForExitAsync(ct);
      }
      catch (OperationCanceledException)
      {
        Kill(process);
        throw;
      }

      string error = await standardError;
      await standardOutput;
      return new RenderProcessResult(process.ExitCode, error);
    }
  }

  private static void Kill(Process process)
  {
    try
    {
      process.Kill(entireProcessTree: true);
      process.WaitForExit(TimeSpan.FromSeconds(10));
    }
    catch (InvalidOperationException)
    {
      // It exited on its own meanwhile.
    }
    catch (Win32Exception)
    {
      // It is exiting and can't be killed any more.
    }
  }

  // Reads to the end (so the child never blocks on a full pipe) but keeps only the first part.
  private static async Task<string> ReadLimitedAsync(StreamReader reader)
  {
    StringBuilder kept = new();
    char[] buffer = new char[4096];
    int read;
    while ((read = await reader.ReadAsync(buffer, CancellationToken.None)) > 0)
    {
      int room = RenderProcessResult.MaxErrorLength - kept.Length;
      if (room > 0)
      {
        kept.Append(buffer, 0, Math.Min(room, read));
      }
    }

    return kept.ToString();
  }
}