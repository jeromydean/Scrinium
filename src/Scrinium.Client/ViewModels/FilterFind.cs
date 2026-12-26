using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The "Find" box over a long filter list (UI-46). It narrows the entries that are loaded; the list's owner loads the rest when
/// the server cut the list short.
/// </summary>
public sealed partial class FilterFind : ObservableObject
{
  /// <summary>The box shows when the list has more entries than this.</summary>
  public const int MinEntries = 10;

  /// <summary>The note when nothing loaded has the text.</summary>
  public const string NoMatchText = "No match.";

  /// <summary>The note when the server has more entries than it lists.</summary>
  public const string CutText = "Only the 200 with the most documents are listed.";

  private readonly Action _changed;

  /// <summary>Creates the box.</summary>
  /// <param name="placeholder">The box's placeholder and accessible name, e.g. "Find a tag".</param>
  /// <param name="changed">Called when the text changed.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public FilterFind(string placeholder, Action changed)
  {
    ArgumentNullException.ThrowIfNull(placeholder);
    ArgumentNullException.ThrowIfNull(changed);
    Placeholder = placeholder;
    _changed = changed;
  }

  /// <summary>The box's placeholder and accessible name.</summary>
  public string Placeholder { get; }

  /// <summary>The text to find anywhere in an entry's name, in any case; blank shows every entry.</summary>
  [ObservableProperty]
  public partial string? Text { get; set; }

  /// <summary><c>true</c> while a text narrows the list.</summary>
  public bool IsActive => !string.IsNullOrWhiteSpace(Text);

  /// <summary>Whether the box shows: the list is long, or a text is narrowing it.</summary>
  [ObservableProperty]
  public partial bool IsVisible { get; private set; }

  /// <summary>What the person should know about the narrowed list, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasNote))]
  public partial string? Note { get; private set; }

  /// <summary><c>true</c> when <see cref="Note"/> is set.</summary>
  public bool HasNote => Note is not null;

  /// <summary>Returns the entries whose name has the text, and updates <see cref="IsVisible"/> and <see cref="Note"/>.</summary>
  /// <param name="rows">The loaded entries.</param>
  /// <param name="label">An entry's name.</param>
  /// <param name="isLong">Whether the list has more than <see cref="MinEntries"/> entries, loaded or not.</param>
  /// <param name="isCut">Whether the server has more entries than it will list.</param>
  /// <param name="isLoading">Whether more entries are on their way, so that "no match" can't be said yet.</param>
  /// <exception cref="ArgumentNullException"><paramref name="rows"/> or <paramref name="label"/> is null.</exception>
  public IReadOnlyList<T> Apply<T>(IReadOnlyList<T> rows, Func<T, string> label, bool isLong, bool isCut = false, bool isLoading = false)
  {
    ArgumentNullException.ThrowIfNull(rows);
    ArgumentNullException.ThrowIfNull(label);
    IsVisible = isLong || IsActive;
    if (!IsActive)
    {
      Note = null;
      return rows;
    }

    string text = (Text ?? string.Empty).Trim();
    List<T> found = rows.Where(r => label(r).Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToList();
    Note = isCut ? CutText : found.Count == 0 && !isLoading ? NoMatchText : null;
    return found;
  }

  partial void OnTextChanged(string? value) => _changed();
}