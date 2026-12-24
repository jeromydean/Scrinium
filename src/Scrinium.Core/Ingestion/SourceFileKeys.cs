using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Ingestion;

/// <summary>
/// Builds the blob key of a source file's own bytes. An original and its conversion are two source files, so each has
/// its own key.
/// </summary>
public static class SourceFileKeys
{
  private const string Name = "source";

  /// <summary>Returns the blob key of a source file's content, e.g. <c>files/7c/0193…7c/source</c>.</summary>
  /// <param name="sourceFileId">The source file.</param>
  /// <exception cref="ArgumentNullException"><paramref name="sourceFileId"/> is null.</exception>
  public static string For(Identity sourceFileId) => BlobKeyPrefix.For(sourceFileId) + Name;
}