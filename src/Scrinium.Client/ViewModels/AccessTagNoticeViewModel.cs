using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The "what changes" notice shown before an Access tag is added or removed (POC-5b, choice 4): a small confirm
/// panel listing what the change does to access, the lines about the user first, with <b>Add tag</b> /
/// <b>Remove tag</b> and <b>Cancel</b>. The host awaits <c>AskAsync</c>, which answers <c>true</c> only when
/// the user confirms. Asking again while the notice is open cancels the earlier question.
/// </summary>
public sealed partial class AccessTagNoticeViewModel : ObservableObject
{
  private TaskCompletionSource<bool>? _answer;

  /// <summary>The lines, the ones about the user first.</summary>
  public ObservableCollection<AccessTagNoticeLine> Lines { get; } = [];

  /// <summary><c>true</c> while the notice waits for an answer.</summary>
  [ObservableProperty]
  public partial bool IsOpen { get; private set; }

  /// <summary>The notice's heading, e.g. "Adding “Coding” changes access".</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(Announcement))]
  public partial string Heading { get; private set; } = string.Empty;

  /// <summary>The confirm button's text: "Add tag", "Remove tag" or "Apply".</summary>
  [ObservableProperty]
  public partial string ConfirmText { get; private set; } = string.Empty;

  /// <summary>What screen readers announce when the notice opens: the heading and every line.</summary>
  public string Announcement => Lines.Count == 0 ? Heading : string.Concat(Heading, ". ", string.Join(". ", Lines.Select(l => l.Text)));

  /// <summary>Returns the heading for one tag, e.g. "Adding “Coding” changes access".</summary>
  public static string HeadingFor(string tagName, bool add) =>
    string.Format(CultureInfo.InvariantCulture, add ? "Adding \u201C{0}\u201D changes access" : "Removing \u201C{0}\u201D changes access", tagName);

  /// <summary>Shows the notice for adding or removing one tag and waits for the answer.</summary>
  /// <param name="tagName">The tag's name.</param>
  /// <param name="add"><c>true</c> to add, <c>false</c> to remove.</param>
  /// <param name="lines">What the change does.</param>
  /// <returns><c>true</c> when the user confirmed; <c>false</c> on Cancel or when asked again.</returns>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public Task<bool> AskAsync(string tagName, bool add, IReadOnlyList<AccessTagEffectLine> lines)
  {
    ArgumentNullException.ThrowIfNull(tagName);
    return AskAsync(HeadingFor(tagName, add), add ? "Add tag" : "Remove tag", lines);
  }

  /// <summary>Shows the notice with its own heading and confirm text (bulk changes) and waits for the answer.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public Task<bool> AskAsync(string heading, string confirmText, IReadOnlyList<AccessTagEffectLine> lines)
  {
    ArgumentNullException.ThrowIfNull(heading);
    ArgumentNullException.ThrowIfNull(confirmText);
    ArgumentNullException.ThrowIfNull(lines);
    Answer(false);
    Lines.Clear();
    foreach (AccessTagEffectLine line in lines.Where(l => l.AboutCaller).Concat(lines.Where(l => !l.AboutCaller)))
    {
      Lines.Add(new AccessTagNoticeLine(line.Text, line.AboutCaller));
    }

    Heading = heading;
    ConfirmText = confirmText;
    OnPropertyChanged(nameof(Announcement));
    // Continuations run inline on Confirm or Cancel, on the UI thread that pressed the button.
    TaskCompletionSource<bool> answer = new();
    _answer = answer;
    IsOpen = true;
    return answer.Task;
  }

  /// <summary>The confirm button, or Enter.</summary>
  [RelayCommand]
  private void Confirm() => Answer(true);

  /// <summary>Cancel, Esc, or the notice was dismissed: nothing changes.</summary>
  [RelayCommand]
  private void Cancel() => Answer(false);

  private void Answer(bool confirmed)
  {
    TaskCompletionSource<bool>? answer = _answer;
    _answer = null;
    IsOpen = false;
    answer?.TrySetResult(confirmed);
  }
}