namespace Scrinium.Core.Search;

/// <summary>
/// The values the search index sorts titles and authors by (UI-30). A title sort orders a document by
/// its own title, else its file's title, else its file name: the same precedence as the desktop's
/// table title, so the order matches what the table shows.
/// </summary>
public static class SortTitle
{
  /// <summary>The longest sort value, in characters; longer values are cut.</summary>
  public const int MaxLength = 256;

  /// <summary>
  /// Returns the title a document sorts by: <paramref name="title"/> if it isn't blank, else
  /// <paramref name="fileTitle"/> if it isn't blank, else <paramref name="fileName"/>; trimmed and cut to
  /// <see cref="MaxLength"/> characters. <c>null</c> when all three are blank.
  /// </summary>
  /// <param name="title">The bundle's own title, or <c>null</c>.</param>
  /// <param name="fileTitle">The original file's title metadata, or <c>null</c>.</param>
  /// <param name="fileName">The original file's name, or <c>null</c>.</param>
  public static string? For(string? title, string? fileTitle, string? fileName) =>
    Key(title) ?? Key(fileTitle) ?? Key(fileName);

  /// <summary>
  /// Returns <paramref name="value"/> trimmed and cut to <see cref="MaxLength"/> characters, or
  /// <c>null</c> when it is blank. The author sort value is the file author passed through this.
  /// </summary>
  public static string? Key(string? value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return null;
    }

    string trimmed = value.Trim();
    if (trimmed.Length <= MaxLength)
    {
      return trimmed;
    }

    // Don't cut a surrogate pair in half.
    int length = char.IsHighSurrogate(trimmed[MaxLength - 1]) ? MaxLength - 1 : MaxLength;
    return trimmed[..length].TrimEnd();
  }
}