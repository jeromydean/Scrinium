using Scrinium.Ingestion;

namespace Scrinium.Processing;

/// <summary>
/// The processing worker's parsed command line. The first argument is a command unless it starts with
/// <c>-</c>; without a command, all arguments go to the host as configuration (e.g.
/// <c>--environment Development</c>). <c>render &lt;request.json&gt; &lt;output-dir&gt;</c> takes exactly
/// those two paths.
/// </summary>
/// <param name="Kind">What to do.</param>
/// <param name="HostArgs">The arguments for the host's configuration (for <see cref="ProcessingCommandKind.Run"/>).</param>
/// <param name="RequestPath">For <see cref="ProcessingCommandKind.Render"/>, the request file.</param>
/// <param name="OutputDirectory">For <see cref="ProcessingCommandKind.Render"/>, the output directory.</param>
/// <param name="ErrorMessage">For <see cref="ProcessingCommandKind.Invalid"/>, what's wrong and the usage.</param>
public sealed record ProcessingCommand(
  ProcessingCommandKind Kind,
  IReadOnlyList<string> HostArgs,
  string? RequestPath = null,
  string? OutputDirectory = null,
  string? ErrorMessage = null)
{
  /// <summary>The command that renders one file (<see cref="ProcessRenderRunner.RenderCommandName"/>).</summary>
  public const string RenderCommand = ProcessRenderRunner.RenderCommandName;

  /// <summary>How to call the processing worker.</summary>
  public const string Usage =
    """
    Usage: Scrinium.Processing [command] [host options]
      (no command)                        Run the processing worker: turn uploads into sheets and
                                          render missing renditions.
      render <request.json> <output-dir>  Render one file as the request asks, write the files and
                                          manifest.json into the existing output directory, and exit
                                          (0 rendered, 3 rejected, 1 bad arguments, 2 failed). The
                                          processing worker runs this in a child process.
    """;

  /// <summary>Parses the process arguments.</summary>
  /// <param name="args">The arguments passed to <c>Main</c>.</param>
  /// <returns>The command.</returns>
  public static ProcessingCommand Parse(IReadOnlyList<string> args)
  {
    ArgumentNullException.ThrowIfNull(args);

    if (args.Count == 0 || args[0].StartsWith('-'))
    {
      return new ProcessingCommand(ProcessingCommandKind.Run, args);
    }

    if (string.Equals(args[0], RenderCommand, StringComparison.Ordinal))
    {
      if (args.Count != 3 || string.IsNullOrWhiteSpace(args[1]) || string.IsNullOrWhiteSpace(args[2]))
      {
        return Invalid("render needs exactly two arguments: the request file and the output directory.");
      }

      return new ProcessingCommand(ProcessingCommandKind.Render, [], args[1], args[2]);
    }

    return Invalid("Unknown command '" + args[0] + "'.");
  }

  private static ProcessingCommand Invalid(string problem) =>
    new(ProcessingCommandKind.Invalid, [], ErrorMessage: problem + Environment.NewLine + Usage);
}