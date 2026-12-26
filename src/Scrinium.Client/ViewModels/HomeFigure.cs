using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Home;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One key figure on Home (UI-23a): a button with a number that opens what it counts. When its number couldn't be
/// loaded, the click tries again instead.
/// </summary>
public sealed partial class HomeFigure : ObservableObject
{
  /// <summary>The note of a figure that couldn't be loaded.</summary>
  public const string FailedNote = "Couldn't load. Try again";

  private readonly Action _open;
  private readonly Func<Task> _retry;

  /// <summary>Creates the figure.</summary>
  /// <param name="caption">What it counts.</param>
  /// <param name="note">The line below the number.</param>
  /// <param name="open">Opens what it counts.</param>
  /// <param name="retry">Loads its part again.</param>
  public HomeFigure(string caption, string note, Action open, Func<Task> retry)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(caption);
    ArgumentNullException.ThrowIfNull(note);
    ArgumentNullException.ThrowIfNull(open);
    ArgumentNullException.ThrowIfNull(retry);
    Caption = caption;
    Note = note;
    _open = open;
    _retry = retry;
  }

  /// <summary>What it counts, e.g. "Added this week".</summary>
  public string Caption { get; }

  /// <summary><see cref="Caption"/> as the small heading shows it: in capitals.</summary>
  public string Heading => Caption.ToUpperInvariant();

  /// <summary>The number, or <c>null</c> while it is unknown.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ValueText), nameof(AccessibleName), nameof(IsAboveZero))]
  public partial long? Value { get; internal set; }

  /// <summary>The line below the number.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(NoteText), nameof(AccessibleName))]
  public partial string Note { get; internal set; }

  /// <summary><c>true</c> when the number couldn't be loaded.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ValueText), nameof(NoteText), nameof(AccessibleName), nameof(IsAboveZero))]
  public partial bool HasFailed { get; internal set; }

  /// <summary>Whether the figure is shown.</summary>
  [ObservableProperty]
  public partial bool IsVisible { get; internal set; } = true;

  /// <summary>The number as shown, or a dash.</summary>
  public string ValueText => HasFailed || Value is null ? HomeText.NoValue : FacetCountText.Of(Value);

  /// <summary>The line below the number, or that loading failed.</summary>
  public string NoteText => HasFailed ? FailedNote : Note;

  /// <summary><c>true</c> for a known number above 0 (the view then colours some figures).</summary>
  public bool IsAboveZero => !HasFailed && Value > 0;

  /// <summary>"Added this week: 1,306, 412 by you".</summary>
  public string AccessibleName => Caption + ": " + (HasFailed || Value is null ? "unknown" : ValueText) + ", " + NoteText;

  /// <summary>The click.</summary>
  [RelayCommand]
  private Task OpenAsync()
  {
    if (HasFailed)
    {
      return _retry();
    }

    _open();
    return Task.CompletedTask;
  }
}