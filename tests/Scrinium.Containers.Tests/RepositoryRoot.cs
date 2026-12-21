namespace Scrinium.Containers.Tests;

/// <summary>Finds the repository root: the nearest folder above the test binaries that holds <c>docker-compose.yml</c>.</summary>
public static class RepositoryRoot
{
  /// <summary>The compose file's name.</summary>
  public const string ComposeFileName = "docker-compose.yml";

  /// <summary>Returns the path of the repository's <c>docker-compose.yml</c>.</summary>
  /// <exception cref="InvalidOperationException">No folder above the test binaries has one.</exception>
  public static string ComposeFilePath()
  {
    for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
    {
      string candidate = Path.Combine(dir.FullName, ComposeFileName);
      if (File.Exists(candidate))
      {
        return candidate;
      }
    }

    throw new InvalidOperationException($"No {ComposeFileName} found above {AppContext.BaseDirectory}.");
  }

  /// <summary>Returns the path of the Tika server settings the dev stack mounts (<c>docker/tika/tika-config.json</c>).</summary>
  /// <exception cref="InvalidOperationException">No folder above the test binaries has a <c>docker-compose.yml</c>.</exception>
  public static string TikaConfigPath() =>
    Path.Combine(
      Path.GetDirectoryName(ComposeFilePath()) ?? throw new InvalidOperationException("The compose file has no folder."),
      "docker",
      "tika",
      "tika-config.json");
}