using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;
using Scrinium.Client.Preferences;
using Scrinium.Client.Viewing;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The Preferences screen (PREF-1): theme, default sort, results view and default viewer zoom. Every control applies
/// and saves at once through <see cref="LocalPreferencesService"/>, and every value follows changes made elsewhere
/// (the top bar's theme switch, the search screen's view buttons). Nothing on it needs the API.
/// </summary>
public sealed partial class PreferencesViewModel : ObservableObject
{
  private static readonly string[] AllProperties =
  [
    nameof(IsThemeSystem), nameof(IsThemeLight), nameof(IsThemeDark),
    nameof(DefaultSortField), nameof(DefaultSortDescending), nameof(CanReverseDefaultSort),
    nameof(DefaultSortDescription), nameof(ReverseDefaultSortLabel),
    nameof(IsViewList), nameof(IsViewTable), nameof(IsViewGrid),
    nameof(DefaultZoom),
  ];

  private readonly LocalPreferencesService _preferences;

  /// <summary>Creates the screen over the person's preferences.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public PreferencesViewModel(LocalPreferencesService preferences, IOptions<ScriniumClientOptions> options)
  {
    ArgumentNullException.ThrowIfNull(preferences);
    ArgumentNullException.ThrowIfNull(options);
    _preferences = preferences;
    FileLocation = Path.GetFullPath(options.Value.PreferencesFilePath);
    preferences.Changed += OnPreferencesChanged;
  }

  /// <summary>The Default zoom box's entries.</summary>
  public static IReadOnlyList<ViewerZoomChoice> ZoomChoices { get; } =
  [
    new(ViewerZoom.FitWidth, "Fit width"),
    new(ViewerZoom.FitPage, "Fit page"),
    new(ViewerZoom.ActualSize, "100%"),
  ];

  /// <summary>The preferences file's full path, shown for support.</summary>
  public string FileLocation { get; }

  /// <summary><c>true</c> when the theme follows the operating system; setting it chooses that.</summary>
  public bool IsThemeSystem
  {
    get => Current.Theme == ThemePreference.System;
    set => SetTheme(value, ThemePreference.System);
  }

  /// <summary><c>true</c> when the theme is always light; setting it chooses that.</summary>
  public bool IsThemeLight
  {
    get => Current.Theme == ThemePreference.Light;
    set => SetTheme(value, ThemePreference.Light);
  }

  /// <summary><c>true</c> when the theme is always dark; setting it chooses that.</summary>
  public bool IsThemeDark
  {
    get => Current.Theme == ThemePreference.Dark;
    set => SetTheme(value, ThemePreference.Dark);
  }

  /// <summary>The default sort's field. Choosing one gives it its default direction, as the search box does.</summary>
  public SearchSortField DefaultSortField
  {
    get => Current.DefaultSortField;
    set => _preferences.Update(p => p.DefaultSortField == value
      ? p
      : p with { DefaultSortField = value, DefaultSortDescending = SearchSortFieldOption.For(value).DefaultDescending });
  }

  /// <summary><c>true</c> when the default sort is descending; never for relevance.</summary>
  public bool DefaultSortDescending => Current.DefaultSortDescending;

  /// <summary><c>true</c> when the default sort's direction can be reversed: every field but relevance.</summary>
  public bool CanReverseDefaultSort => Current.DefaultSortField != SearchSortField.Relevance;

  /// <summary>The default sort in words, e.g. "Sorted by Title, A to Z".</summary>
  public string DefaultSortDescription => SearchSortMapping.Describe(Current.DefaultSortField, Current.DefaultSortDescending);

  /// <summary>The reverse button's tooltip and accessible name, worded as the search screen's.</summary>
  public string ReverseDefaultSortLabel => CanReverseDefaultSort
    ? "Reverse order (now " + SearchSortMapping.DirectionText(Current.DefaultSortField, Current.DefaultSortDescending) + ")"
    : "Reverse order (not for relevance)";

  /// <summary><c>true</c> when results show as a list; setting it chooses that.</summary>
  public bool IsViewList
  {
    get => Current.View == ResultView.List;
    set => SetView(value, ResultView.List);
  }

  /// <summary><c>true</c> when results show as a table; setting it chooses that.</summary>
  public bool IsViewTable
  {
    get => Current.View == ResultView.Table;
    set => SetView(value, ResultView.Table);
  }

  /// <summary><c>true</c> when results show as a grid; setting it chooses that.</summary>
  public bool IsViewGrid
  {
    get => Current.View == ResultView.Grid;
    set => SetView(value, ResultView.Grid);
  }

  /// <summary>The zoom documents opened next start at.</summary>
  public ViewerZoom DefaultZoom
  {
    get => Current.DefaultZoom;
    set => _preferences.Update(p => p with { DefaultZoom = value });
  }

  private LocalPreferences Current => _preferences.Current;

  /// <summary>Reverses the default sort's direction; nothing for relevance.</summary>
  [RelayCommand(CanExecute = nameof(CanReverseDefaultSort))]
  private void ReverseDefaultSort() => _preferences.Update(p => p with { DefaultSortDescending = !p.DefaultSortDescending });

  /// <summary>Puts every preference back to its default, the remembered panels included.</summary>
  [RelayCommand]
  private void Reset() => _preferences.Update(_ => LocalPreferences.Default);

  // A radio button that is unchecked sets false; only the one checked chooses.
  private void SetTheme(bool chosen, ThemePreference theme)
  {
    if (chosen)
    {
      _preferences.Update(p => p with { Theme = theme });
    }
  }

  private void SetView(bool chosen, ResultView view)
  {
    if (chosen)
    {
      _preferences.Update(p => p with { View = view });
    }
  }

  private void OnPreferencesChanged(object? sender, LocalPreferencesChangedEventArgs e)
  {
    foreach (string name in AllProperties)
    {
      OnPropertyChanged(name);
    }

    ReverseDefaultSortCommand.NotifyCanExecuteChanged();
  }
}