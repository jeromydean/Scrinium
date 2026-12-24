using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Inspecting;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The file metadata window (UI-42): every key of one document's files, narrowed by the find box. The rows are those
/// loaded when it was opened, so the window stays as it is when its document's tab closes.
/// </summary>
public sealed partial class FileMetadataViewModel : ObservableObject
{
  /// <summary>What the window says when the find box matches nothing.</summary>
  public const string NoMatchText = "No keys match";

  /// <param name="bundleId">The document.</param>
  /// <param name="documentTitle">The document's display title.</param>
  /// <param name="rows">Every key, in the order shown at first.</param>
  /// <exception cref="ArgumentNullException"><paramref name="documentTitle"/> or <paramref name="rows"/> is null.</exception>
  public FileMetadataViewModel(Guid bundleId, string documentTitle, IReadOnlyList<FileMetadataRow> rows)
  {
    ArgumentNullException.ThrowIfNull(documentTitle);
    ArgumentNullException.ThrowIfNull(rows);
    BundleId = bundleId;
    WindowTitle = "File metadata · " + documentTitle;
    Rows = rows;
    HasSeveralFiles = rows.Select(r => r.FileName).Distinct(StringComparer.Ordinal).Skip(1).Any();
    MatchCount = rows.Count;
  }

  /// <summary>The document the window describes.</summary>
  public Guid BundleId { get; }

  /// <summary>"File metadata · Lease agreement".</summary>
  public string WindowTitle { get; }

  /// <summary>Every key, whatever the find box says.</summary>
  public IReadOnlyList<FileMetadataRow> Rows { get; }

  /// <summary><c>true</c> when the keys belong to more than one file (shows the File column).</summary>
  public bool HasSeveralFiles { get; }

  /// <summary>The find box; a row matches when its name, key, value or file name contains it, ignoring case.</summary>
  [ObservableProperty]
  public partial string? FindText { get; set; }

  /// <summary>How many rows match <see cref="FindText"/>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(CountText))]
  public partial int MatchCount { get; private set; }

  /// <summary>The selected row, whose full value is shown; <c>null</c> for none.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasSelection))]
  public partial FileMetadataRow? SelectedRow { get; set; }

  /// <summary><c>true</c> while a row is selected (enables Copy).</summary>
  public bool HasSelection => SelectedRow is not null;

  /// <summary>"42 keys", "3 of 42 keys" while finding, or <see cref="NoMatchText"/>.</summary>
  public string CountText
  {
    get
    {
      if (Rows.Count > 0 && MatchCount == 0)
      {
        return NoMatchText;
      }

      string all = Rows.Count == 1 ? "1 key" : string.Format(CultureInfo.InvariantCulture, "{0} keys", Rows.Count);
      return MatchCount == Rows.Count ? all : string.Format(CultureInfo.InvariantCulture, "{0} of {1}", MatchCount, all);
    }
  }

  /// <summary>Whether the find box lets <paramref name="row"/> through.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="row"/> is null.</exception>
  public bool Matches(FileMetadataRow row)
  {
    ArgumentNullException.ThrowIfNull(row);
    string find = FindText?.Trim() ?? string.Empty;
    return find.Length == 0
      || row.Name.Contains(find, StringComparison.CurrentCultureIgnoreCase)
      || row.Key.Contains(find, StringComparison.CurrentCultureIgnoreCase)
      || row.Value.Contains(find, StringComparison.CurrentCultureIgnoreCase)
      || (HasSeveralFiles && row.FileName.Contains(find, StringComparison.CurrentCultureIgnoreCase));
  }

  /// <summary>Returns the text Copy puts on the clipboard: one line per row, its name, a tab and its value.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="rows"/> is null.</exception>
  public static string CopyText(IEnumerable<FileMetadataRow> rows)
  {
    ArgumentNullException.ThrowIfNull(rows);
    return string.Join(Environment.NewLine, rows.Select(r => r.Name + "\t" + r.ValueLine));
  }

  partial void OnFindTextChanged(string? value) => MatchCount = Rows.Count(Matches);
}