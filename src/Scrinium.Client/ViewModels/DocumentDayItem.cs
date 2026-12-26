using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Scrinium.Client.ViewModels;

/// <summary>One of a document's own dates in Details (WORK-1): a date picker that saves at once.</summary>
public sealed partial class DocumentDayItem : ObservableObject
{
  private readonly Func<DocumentDayItem, DateOnly?, Task> _save;

  // True while a value from the server is shown, so showing it doesn't save it.
  private bool _showing;

  /// <summary>Creates the row, hidden and without a date.</summary>
  /// <param name="field">The field it saves.</param>
  /// <param name="label">The row's label, e.g. "Due date".</param>
  /// <param name="save">Saves a new date, or <c>null</c> to clear it.</param>
  /// <exception cref="ArgumentException"><paramref name="label"/> is blank.</exception>
  /// <exception cref="ArgumentNullException"><paramref name="save"/> is null.</exception>
  public DocumentDayItem(PropertyField field, string label, Func<DocumentDayItem, DateOnly?, Task> save)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(label);
    ArgumentNullException.ThrowIfNull(save);
    Field = field;
    Label = label;
    _save = save;
  }

  /// <summary>The field it saves.</summary>
  public PropertyField Field { get; }

  /// <summary>The row's label.</summary>
  public string Label { get; }

  /// <summary>The date shown; setting it saves it. Only the date part counts.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasValue), nameof(ValueText))]
  public partial DateTime? Value { get; set; }

  /// <summary><c>true</c> when there is a date (it can be cleared).</summary>
  public bool HasValue => Value is not null;

  /// <summary>The date as text, for someone who can't change it.</summary>
  public string ValueText => Value?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? string.Empty;

  /// <summary>Whether the row shows: it has a date, or the user chose it under "Add…".</summary>
  [ObservableProperty]
  public partial bool IsShown { get; set; }

  /// <summary>"Saved · Undo" beside the date.</summary>
  [ObservableProperty]
  public partial bool IsSaved { get; set; }

  /// <summary>The × button's tooltip and accessible name.</summary>
  public string ClearName => "Clear the " + Label.ToLowerInvariant();

  /// <summary>Undo's accessible name.</summary>
  public string UndoName => "Undo the " + Label.ToLowerInvariant() + " change";

  /// <summary>The save last started; for tests.</summary>
  public Task PendingSave { get; private set; } = Task.CompletedTask;

  /// <summary>Shows the stored date without saving it. A row without a date stays shown when it already was.</summary>
  public void Show(DateOnly? day)
  {
    _showing = true;
    try
    {
      Value = day?.ToDateTime(TimeOnly.MinValue);
      IsShown |= day is not null;
    }
    finally
    {
      _showing = false;
    }
  }

  /// <summary>×: clears the date.</summary>
  [RelayCommand]
  private void Clear() => Value = null;

  partial void OnValueChanged(DateTime? value)
  {
    if (!_showing)
    {
      PendingSave = _save(this, value is DateTime day ? DateOnly.FromDateTime(day) : null);
    }
  }
}