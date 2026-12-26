namespace Scrinium.Client.Api;

/// <summary>The four fixed categories every document status is in (WORK-1), as the API names them.</summary>
public static class StatusCategories
{
  /// <summary>Nobody has started on the document.</summary>
  public const string New = "new";

  /// <summary>Someone is working on it.</summary>
  public const string InProgress = "in_progress";

  /// <summary>The work is finished; the document is closed.</summary>
  public const string Done = "done";

  /// <summary>The work was called off; the document is closed.</summary>
  public const string Canceled = "canceled";

  /// <summary>Every category, in the order shown.</summary>
  public static IReadOnlyList<string> All { get; } = [New, InProgress, Done, Canceled];

  /// <summary>Returns the category's name for people, e.g. "In progress"; an unknown one is returned as it is.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="category"/> is null.</exception>
  public static string Label(string category)
  {
    ArgumentNullException.ThrowIfNull(category);
    return category switch
    {
      New => "New",
      InProgress => "In progress",
      Done => "Done",
      Canceled => "Canceled",
      _ => category,
    };
  }

  /// <summary><c>true</c> for Done and Canceled: nothing is left to do.</summary>
  public static bool IsClosed(string? category) => category is Done or Canceled;

  /// <summary>Returns the category's place in <see cref="All"/>; an unknown one comes last.</summary>
  public static int Order(string? category) => category switch
  {
    New => 0,
    InProgress => 1,
    Done => 2,
    Canceled => 3,
    _ => 4,
  };
}