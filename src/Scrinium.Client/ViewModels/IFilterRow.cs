using System.Windows.Input;

namespace Scrinium.Client.ViewModels;

/// <summary>What a row of a filter list shows and does (SEARCH-23): one option, or a group of them.</summary>
public interface IFilterRow
{
  /// <summary>The text shown.</summary>
  string Label { get; }

  /// <summary>The count beside it, or empty.</summary>
  string CountText { get; }

  /// <summary><c>true</c> when the count is 0.</summary>
  bool IsZeroCount { get; }

  /// <summary>The label for the accessible name, with the count or "left out".</summary>
  string AccessibleLabel { get; }

  /// <summary>The check box: <c>true</c> when picked, <c>null</c> for a group picked or left out in part.</summary>
  bool? IsChecked { get; }

  /// <summary><c>true</c> when the option, or the whole group, is left out.</summary>
  bool IsExcluded { get; }

  /// <summary>The text of the button that leaves the option out, or stops leaving it out.</summary>
  string ExcludeText { get; }

  /// <summary>That button's tooltip and accessible name.</summary>
  string ExcludeName { get; }

  /// <summary>The box or chip was clicked: picks an option that is off, else turns it off.</summary>
  ICommand ToggleCommand { get; }

  /// <summary>Leaves the option out, or stops leaving it out.</summary>
  ICommand ToggleExcludedCommand { get; }
}