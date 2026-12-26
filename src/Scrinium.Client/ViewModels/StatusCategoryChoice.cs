using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>One category a Records manager can put a status in (WORK-1).</summary>
/// <param name="Category">One of <see cref="StatusCategories"/>.</param>
/// <param name="Description">What the category means.</param>
public sealed record StatusCategoryChoice(string Category, string Description)
{
  /// <summary>Every category, in order.</summary>
  public static IReadOnlyList<StatusCategoryChoice> All { get; } =
  [
    new(StatusCategories.New, "Nobody has started"),
    new(StatusCategories.InProgress, "Someone is working on it"),
    new(StatusCategories.Done, "Finished: never overdue"),
    new(StatusCategories.Canceled, "Called off: never overdue"),
  ];

  /// <summary>The category's name, e.g. "In progress".</summary>
  public string Name => StatusCategories.Label(Category);

  /// <summary>Returns <see cref="Name"/>, so a box shows the text.</summary>
  public override string ToString() => Name;
}