using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Help;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The top bar's Help menu (HELP-1): keyboard shortcuts, the user guide's address, and About with the version and the
/// shipped third-party notices. Search syntax is the search box's own help (UI-15). No backend.
/// </summary>
public sealed partial class HelpViewModel : ObservableObject
{
  /// <summary>The About dialog's line on Scrinium's own license.</summary>
  public const string LicenseText = "Scrinium is free software under the MIT license. It includes the third-party software listed below, under their own licenses.";

  private readonly IThirdPartyNotices _notices;

  // Bumped by every notice selection; an older text answer is dropped.
  private int _noticeGeneration;

  /// <summary>Creates the Help menu's content.</summary>
  /// <param name="userGuideUrl">Where the User guide leads (<see cref="ScriniumClientOptions.UserGuideUrl"/>).</param>
  /// <param name="notices">The shipped license and notice texts.</param>
  /// <param name="version">The app's version as shown, e.g. "1.0.0 (abc1234)" (<see cref="AppVersion"/>).</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public HelpViewModel(Uri userGuideUrl, IThirdPartyNotices notices, string version)
  {
    ArgumentNullException.ThrowIfNull(userGuideUrl);
    ArgumentNullException.ThrowIfNull(notices);
    ArgumentNullException.ThrowIfNull(version);
    UserGuideUrl = userGuideUrl;
    _notices = notices;
    VersionText = "Version " + version;
  }

  /// <summary>Where the User guide leads.</summary>
  public Uri UserGuideUrl { get; }

  /// <summary>"Version 1.0.0 (abc1234)".</summary>
  public string VersionText { get; }

  /// <summary>The keyboard shortcuts, by where they work.</summary>
  public IReadOnlyList<KeyboardShortcutGroup> ShortcutGroups { get; } = KeyboardShortcuts.Groups;

  /// <summary>The shipped license and notice texts, loaded by <see cref="LoadNoticesCommand"/>.</summary>
  public ObservableCollection<ThirdPartyNotice> Notices { get; } = [];

  /// <summary>The notice whose text is shown; setting it loads the text.</summary>
  [ObservableProperty]
  public partial ThirdPartyNotice? SelectedNotice { get; set; }

  /// <summary>The selected notice's text; empty while none is selected or it loads.</summary>
  [ObservableProperty]
  public partial string NoticeText { get; private set; } = string.Empty;

  /// <summary>Why the notices could not be listed or read, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasNoticeError))]
  public partial string? NoticeError { get; private set; }

  /// <summary><c>true</c> when <see cref="NoticeError"/> is set.</summary>
  public bool HasNoticeError => NoticeError is not null;

  /// <summary>
  /// Lists the notices the first time (the About dialog opens) and shows the first one; later calls change nothing.
  /// </summary>
  [RelayCommand]
  public async Task LoadNoticesAsync(CancellationToken ct)
  {
    if (Notices.Count > 0)
    {
      return;
    }

    try
    {
      NoticeError = null;
      foreach (ThirdPartyNotice notice in await _notices.ListAsync(ct))
      {
        Notices.Add(notice);
      }

      if (Notices.Count == 0)
      {
        NoticeError = "The third-party notices were not found next to the app.";
        return;
      }

      SelectedNotice = Notices[0];
    }
    catch (IOException ex)
    {
      NoticeError = "The third-party notices could not be listed: " + ex.Message;
    }
    catch (UnauthorizedAccessException ex)
    {
      NoticeError = "The third-party notices could not be listed: " + ex.Message;
    }
  }

  /// <summary>The load of the selected notice's text; completes when <see cref="NoticeText"/> is set. Never faults.</summary>
  public Task NoticeTextLoading { get; private set; } = Task.CompletedTask;

  partial void OnSelectedNoticeChanged(ThirdPartyNotice? value)
  {
    NoticeTextLoading = LoadNoticeTextAsync(value);
  }

  private async Task LoadNoticeTextAsync(ThirdPartyNotice? notice)
  {
    int generation = ++_noticeGeneration;
    NoticeText = string.Empty;
    if (notice is null)
    {
      return;
    }

    try
    {
      string text = await _notices.ReadAsync(notice);
      if (generation == _noticeGeneration)
      {
        NoticeError = null;
        NoticeText = text;
      }
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
    {
      if (generation == _noticeGeneration)
      {
        NoticeError = notice.Name + " could not be read: " + ex.Message;
      }
    }
  }
}