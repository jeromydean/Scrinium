namespace Scrinium.Processing;

/// <summary>What the processing worker process does, chosen by <see cref="ProcessingCommand.Parse"/>.</summary>
public enum ProcessingCommandKind
{
  /// <summary>Run as a service and process ingestion jobs and rendition requests (no command given).</summary>
  Run,

  /// <summary>Render one file into a directory, then exit (the child process of the out-of-process splitter).</summary>
  Render,

  /// <summary>The arguments name no known command, or the command's arguments are wrong; print the usage and exit with code 1.</summary>
  Invalid,
}