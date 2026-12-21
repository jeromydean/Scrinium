namespace Scrinium.Ingestion;

/// <summary>
/// How to start the processing worker's own executable again, for the <c>render</c> command: the
/// program to run and the arguments that come before <c>render</c>.
/// </summary>
/// <param name="FileName">The program: the processing worker's executable, or <c>dotnet</c>.</param>
/// <param name="LeadingArguments">Arguments before the command: the processing worker's assembly when run through <c>dotnet</c>.</param>
public sealed record RenderCommandLine(string FileName, IReadOnlyList<string> LeadingArguments)
{
  /// <summary>The command line of the current process (the processing worker).</summary>
  /// <exception cref="InvalidOperationException">The process path is not known.</exception>
  public static RenderCommandLine ForCurrentProcess() =>
    Resolve(
      Environment.ProcessPath ?? throw new InvalidOperationException("The processing worker's executable path is not known."),
      System.Reflection.Assembly.GetEntryAssembly()?.Location);

  /// <summary>
  /// The command line for a process started as <paramref name="processPath"/>: the same executable, or,
  /// when that is the <c>dotnet</c> host, <c>dotnet &lt;entry assembly&gt;</c>.
  /// </summary>
  /// <param name="processPath">The current process's executable.</param>
  /// <param name="entryAssemblyPath">The entry assembly's path, needed when the host is <c>dotnet</c>.</param>
  /// <exception cref="ArgumentException"><paramref name="processPath"/> is blank.</exception>
  /// <exception cref="InvalidOperationException">The host is <c>dotnet</c> but the entry assembly is not known.</exception>
  public static RenderCommandLine Resolve(string processPath, string? entryAssemblyPath)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(processPath);

    string name = Path.GetFileNameWithoutExtension(processPath);
    if (!string.Equals(name, "dotnet", StringComparison.OrdinalIgnoreCase))
    {
      return new RenderCommandLine(processPath, []);
    }

    if (string.IsNullOrWhiteSpace(entryAssemblyPath))
    {
      throw new InvalidOperationException("The processing worker runs through dotnet, but its assembly path is not known.");
    }

    return new RenderCommandLine(processPath, [entryAssemblyPath]);
  }
}