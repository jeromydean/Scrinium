using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>One status of a document type in Settings → Document types (WORK-1).</summary>
/// <param name="Status">The status.</param>
/// <param name="IsFirst"><c>true</c> for the starting status, which can't move up.</param>
/// <param name="IsLast"><c>true</c> for the last one, which can't move down.</param>
public sealed record TypeStatusItem(StatusSummary Status, bool IsFirst, bool IsLast)
{
  /// <summary>The name, with " (archived)" for an archived status.</summary>
  public string Label => Status.Archived ? Status.Name + " (archived)" : Status.Name;

  /// <summary>The category in words, with "starting status" for the first one.</summary>
  public string Detail => StatusCategories.Label(Status.Category) + (IsFirst ? " · starting status" : string.Empty);

  /// <summary><c>true</c> when it can move up.</summary>
  public bool CanMoveUp => !IsFirst;

  /// <summary><c>true</c> when it can move down.</summary>
  public bool CanMoveDown => !IsLast;

  /// <summary>The up button's accessible name.</summary>
  public string MoveUpName => "Move " + Status.Name + " up";

  /// <summary>The down button's accessible name.</summary>
  public string MoveDownName => "Move " + Status.Name + " down";

  /// <summary>The remove button's accessible name.</summary>
  public string RemoveName => "Remove " + Status.Name + " from the type";
}