namespace Scrinium.Worker;

/// <summary>
/// The Worker's parsed command line. The first argument is a command unless it starts with <c>-</c>;
/// the arguments after the command (or all of them, without one) go to the host as configuration,
/// e.g. <c>--environment Development</c>.
/// </summary>
/// <param name="Kind">What to do.</param>
/// <param name="HostArgs">The arguments for the host's configuration.</param>
/// <param name="ErrorMessage">For <see cref="WorkerCommandKind.Invalid"/>, what's wrong and the usage.</param>
public sealed record WorkerCommand(WorkerCommandKind Kind, IReadOnlyList<string> HostArgs, string? ErrorMessage = null)
{
  /// <summary>The command that rebuilds the search index.</summary>
  public const string RebuildSearchIndexCommand = "rebuild-search-index";

  /// <summary>How to call the Worker.</summary>
  public const string Usage =
    """
    Usage: Scrinium.Worker [command] [host options]
      (no command)            Run the Worker: process the outbox and keep the search index in sync.
      rebuild-search-index    Rebuild the search index into a new index with the live index's
                              settings, move the alias to it, then exit. Search keeps working,
                              and a running Worker may take the rebuild over.
    """;

  /// <summary>Parses the process arguments.</summary>
  /// <param name="args">The arguments passed to <c>Main</c>.</param>
  /// <returns>The command.</returns>
  public static WorkerCommand Parse(IReadOnlyList<string> args)
  {
    ArgumentNullException.ThrowIfNull(args);

    if (args.Count == 0 || args[0].StartsWith('-'))
    {
      return new WorkerCommand(WorkerCommandKind.Run, args);
    }

    string[] rest = args.Skip(1).ToArray();
    if (string.Equals(args[0], RebuildSearchIndexCommand, StringComparison.Ordinal))
    {
      return new WorkerCommand(WorkerCommandKind.RebuildSearchIndex, rest);
    }

    return new WorkerCommand(WorkerCommandKind.Invalid, rest, "Unknown command '" + args[0] + "'." + Environment.NewLine + Usage);
  }
}