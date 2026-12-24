# PREF-1: Personal preferences on the machine, a Preferences screen and a theme switch

**PLAN item:** Backlog §1 "Features", group "Per-user state": PREF-1. **Status:** ready. Written 2026-12-23. The user's answers are in **Decisions already made**. One session, no slices.

**Builds on UI-30** (done 2026-12-23): `Scrinium.Client/Preferences/`, `SearchSortField`, `SearchSortFieldOption`, `SearchSortMapping`, `ResultView`, and the view buttons. The names below were checked against UI-30's shipped code; if one still differs, use UI-30's name.

**Goal:** Every user has a Preferences screen, opened from their own rail entry, with theme, default sort, results view and default viewer zoom. A one-click theme switch sits in the top bar. The filter panel and the inspector open the way they were left. All of it is kept in UI-30's JSON file on the machine and comes back on the next start. The admins' Settings area no longer has a Personal group.

**What exists (read before writing code):**
- The machine's preferences file (UI-30): `LocalPreferences` (only `View` today), `ILocalPreferencesStore` (`Load()`, `SaveAsync`), `JsonFileLocalPreferencesStore` (temporary file then move; a bad file gives the defaults), and `ScriniumClientOptions.PreferencesFilePath` (`%LOCALAPPDATA%\Scrinium\desktop-preferences.json`, `~/.local/share/Scrinium/…` on Linux). It is registered in `ClientServiceCollectionExtensions` with `TryAddSingleton`. Tests: `JsonFileLocalPreferencesStoreTests`, and the `TestPreferences` helpers in `Scrinium.Client.Tests` and `Scrinium.Desktop.Tests`.
- `SearchViewModel` calls `preferences.Load()` in its constructor and saves `new LocalPreferences(value)` on each view change (`PendingPreferencesSave`). **That call would wipe every other field once the file holds more than the view**, which is why this spec adds one shared service.
- Sort: `SearchViewModel.SelectedSortField`, `IsSortDescending`, `SetSort(field, descending)` (one search when results are shown), `SearchSortFieldOption.All` / `.For(field).DefaultDescending`, and `SearchSortMapping.Describe` / `DirectionText`. With a blank query, Relevance already means newest first (`OpenSearchSearchService.BuildSort`). `SearchViewModel.Clear()` (sign-out) doesn't reset the sort today.
- `SearchViewModel.PageSize` (50) is the load-more batch size, not something a user picks.
- Theme: `App.axaml` has `RequestedThemeVariant="Default"` (follows the OS). The main window copies its `RequestedThemeVariant` to Dock's floating windows (`MainWindow.axaml.cs` ~316 and ~361). `TopBar.ShowHelpWindow` gives dialogs `owner.ActualThemeVariant`. Live checks set `Window.RequestedThemeVariant` to Light or Dark for screenshots, then back to `null`.
- Filter panel: `SearchFiltersViewModel.IsOpen` (default `true`). `SearchView.axaml.cs` (~228) closes it when the search area gets narrow and reopens it when it widens (`_filtersOpenBeforeNarrow`). `MainWindowViewModel.IsSearchNarrow` says which applies.
- Inspector: `DocumentWorkspaceViewModel.IsInspectorOpen` is shared by every open document and is not kept between sessions. Its remark says "saved preferences come with PREF-1".
- Viewer zoom: `DocumentViewModel`'s constructor sets `Zoom = ZoomOption.FitWidth`. `ZoomOption` has `FitWidth`, `FitPage` and the levels 50–200%. Documents are created in `DocumentWorkspaceViewModel.Add` (~190), and there are 4 `new DocumentViewModel(` call sites in src and tests.
- Rail: `Views/Shell/NavRail.axaml`. The bottom `StackPanel` holds `RailSettings` (label "Admin", visible only with `CanUseAdmin`). Rail buttons are 64 px wide, labels 10.5 px.
- Areas: `AppArea` (`Search`, `Processing`, `Settings`), `MainWindowViewModel.ActiveArea`, `ShowSettingsCommand`, `IsSettingsShown`, and `LeaveProcessing()` (Escape leaves Processing and Settings). The main window shows the Settings area in place of the dock; copy how it hides the dock (and its native web views) for the new area.
- Settings area: `Views/Settings/SettingsView.axaml`. Its **PERSONAL** group holds three planned entries: `NavPreferences` (`PlannedFeatures.SettingsPreferences`, PREF-1), `NavNotifications` (`SettingsNotifications`, NOTIFY-1) and `NavSavedSearches` (`SettingsSavedSearches`, SEARCH-18).
- Top bar: `Views/Shell/TopBar.axaml(.cs)`: Upload, `NotificationsButton` (planned), `HelpButton` with its menu, then the avatar, name and sign out.
- Copy: view model `MainWindowViewModel.cs` / `MainWindowViewModelTests.cs`; headless view `MainWindowTests.Settings.cs` and UI-30's `MainWindowTests.ResultViews.cs`; live check UI-30's `ResultViewsCheck.cs` (it already reopens a window on the same temporary preferences file).

**Decisions already made (don't revisit):**
1. **Preferences stay on the machine, not on the server** (user, 2026-12-23; replaces the recorded decision "Preferences on the server, layout on the machine"). They live in UI-30's `desktop-preferences.json`, one file per OS account, not per Scrinium user, because:
   - the theme must apply before sign-in (the sign-in screen, the signed-out window), so server-side settings would flash the OS theme on every start;
   - the file needs no table, migration, API or container tests, and keeps working when the API is down.

   Nothing in the file is a secret or personal data. Roaming between machines is dropped for now. The web client (LATER-3) decides later how it keeps preferences: in the browser, or server-side ones for both clients. No PREF-2 item.
2. **One shared service owns the preferences** (`LocalPreferencesService`, singleton). It loads the file once and holds the current value. Every change is a read-modify-write through `Update`. Saves run one at a time, and each writes the latest value. No class calls `ILocalPreferencesStore` directly except this service.
3. **"Page size" is dropped.** Results load 50 at a time as you scroll in all three views, so a user setting would change nothing visible.
4. **"Dashboard layout" is not part of PREF-1.** The dashboard doesn't exist; UI-23 adds its own field to the same file when it ships.
5. **Default sort is explicit** (user, 2026-12-23). It is chosen on the Preferences screen, and the app starts with it, as does each sign-in (after `Clear`). Sorting during a session never changes it. Choosing a new default also applies it to the search screen at once (one search if results are shown), so the person sees what they picked. The default is Relevance, which is newest first when the box is empty.
6. **Theme: Match system, Light or Dark**, default Match system. It is applied to the whole application (`Application.Current.RequestedThemeVariant`), so every window, dialog, floating dock window and flyout follows it. The live checks' `Window.RequestedThemeVariant = null` then falls back to the person's choice.
7. **Theme switch in the top bar: a one-click toggle** (user, 2026-12-23). A sun/moon button beside Help flips between light and dark at once, based on the theme shown now (under Match system it flips to the opposite of the OS theme). It sets Light or Dark explicitly; Match system is chosen again only on the Preferences screen.
8. **Extras** (user, 2026-12-23):
   - **Default viewer zoom:** Fit width (default), Fit page or 100%, for documents opened afterwards.
   - **Filter panel:** whether it is open is remembered, not shown on the screen. Only the person's own opens and closes count; the automatic close when the search area gets narrow is never saved.
   - **Inspector:** whether it is open is remembered, not shown on the screen.
9. **The Preferences screen is its own area** (`AppArea.Preferences`), opened from a rail entry every user sees, also when signed out, because nothing on it needs the API. It is not part of Settings.
10. **Settings loses its PERSONAL group** (user, 2026-12-23: everything personal behind the Admin button moves here). `SettingsPreferences` is removed: it ships now. `SettingsNotifications` (NOTIFY-1) and `SettingsSavedSearches` (SEARCH-18) are renamed `PreferencesNotifications` and `PreferencesSavedSearches` and shown as planned rows on the Preferences screen. They are moved, not removed: their PLAN items are still open.
11. **Changes apply and save at once.** There is no Save button. "Reset to defaults" puts every field back, including the results view, filter panel and inspector.
12. **A bad file degrades one field at a time.** An unknown or wrong-typed value gives that field's default and keeps the others. Unknown properties are ignored. A missing, empty or non-object file gives all defaults. Nothing throws at startup.
13. **Accepted limits:**
    - two copies of the app running at once each keep their own value, and the last one to save wins (no file watching);
    - a save still running when the app exits may lose that last change (saves start right away and are small).
14. **Breaking changes are fine** (development phase). There's no compatibility code for UI-30's one-field file: it reads fine anyway, because missing fields get their defaults.

**Changes:**

1. **Preference values** (`Scrinium.Client`).
   - New enum `Preferences/ThemePreference`: `System`, `Light`, `Dark`.
   - New enum `Viewing/ViewerZoom`: `FitWidth`, `FitPage`, `ActualSize`.
   - `ZoomOption` gets `ActualSize` (the existing 100% entry of `All`) and `ZoomOption For(ViewerZoom zoom)`, which throws `ArgumentOutOfRangeException` for an undefined value.
   - `LocalPreferences` becomes:
     ```csharp
     public sealed record LocalPreferences(
       ResultView View = ResultView.List,
       ThemePreference Theme = ThemePreference.System,
       SearchSortField DefaultSortField = SearchSortField.Relevance,
       bool DefaultSortDescending = false,
       ViewerZoom DefaultZoom = ViewerZoom.FitWidth,
       bool FilterPanelOpen = true,
       bool InspectorOpen = false)
     ```
     It gets a `Normalized()` method that returns a copy with `DefaultSortDescending = false` when `DefaultSortField` is Relevance. `Default` stays `new()`. Update its remark: it holds the person's preferences and the remembered panels, all on the machine (PREF-1).
   - The JSON property names are camelCase (`view`, `theme`, `defaultSortField`, `defaultSortDescending`, `defaultZoom`, `filterPanelOpen`, `inspectorOpen`). Enums are written as their names.

2. **Reading the file field by field** (`JsonFileLocalPreferencesStore.Load`).
   - Parse the file with `JsonDocument`. A root that isn't an object gives all defaults, as do a missing or empty file (unchanged).
   - Read each known property on its own:
     - an enum must be a JSON string equal (ordinal) to one of `Enum.GetNames<T>()`, so numbers and numeric strings such as `"1"` are rejected;
     - a bool must be JSON `true` or `false`.
   - A missing or invalid property gives its default. If any property was invalid, log one warning that names those properties (a new `[LoggerMessage]`).
   - Return `Normalized()`.
   - `SaveAsync` is unchanged (it serializes the record).
   - `Load` no longer uses `JsonSerializer` and stays exception-safe (the same `catch` list).

3. **`LocalPreferencesService`** (new, `Scrinium.Client/Preferences/`, `sealed`).
   - Constructor: `(ILocalPreferencesStore store)`. It calls `store.Load()` once.
   - `LocalPreferences Current { get; }`.
   - `event EventHandler<LocalPreferencesChangedEventArgs>? Changed`. The args are a new `sealed` class in its own file with `Previous` and `Current`.
   - `void Update(Func<LocalPreferences, LocalPreferences> change)`, called on the UI thread:
     - throws `ArgumentNullException`;
     - applies `change(Current).Normalized()`;
     - does nothing when the result equals `Current`;
     - otherwise sets `Current`, raises `Changed` once and starts a save.
   - `Task PendingSave { get; }` is for tests. Saves are chained: each waits for the one before, then writes the then-current value unless it equals the last value written. That way rapid changes end with the last value on disk, and no two writes overlap. Write with `CancellationToken.None`: a save is never cancelled by the UI.
   - Register it in `ClientServiceCollectionExtensions` as a singleton after the store. Update the extension's remark.

4. **Search** (`SearchViewModel`).
   - The constructor takes `LocalPreferencesService` in place of `ILocalPreferencesStore`.
   - At start: `ResultView = Current.View`, and the sort is set from `Current.DefaultSortField`/`DefaultSortDescending` without searching.
   - A view change calls `Update(p => p with { View = value })`. Remove `PendingPreferencesSave`; tests use `PendingSave`.
   - On `Changed`:
     - a different `View` sets `ResultView` (no save loop: an equal value does nothing);
     - a different default sort calls `SetSort` with it, so it searches once when results are shown.
   - Sort changes in the session (box, reverse button, table headers) never call `Update`.
   - `Clear()` puts the sort back to the default without searching.

5. **Documents** (`DocumentWorkspaceViewModel`, `DocumentViewModel`).
   - `DocumentViewModel` gets an optional constructor parameter `ZoomOption? zoom = null`, meaning Fit width. The other call sites stay unchanged.
   - The workspace takes `LocalPreferencesService`:
     - it creates each new document with `ZoomOption.For(Current.DefaultZoom)`;
     - it starts with `IsInspectorOpen = Current.InspectorOpen`;
     - `OnIsInspectorOpenChanged` calls `Update(p => p with { InspectorOpen = value })`.
     - Documents already open keep their zoom when the default changes.
   - Update the `IsInspectorOpen` remark.

6. **Main window view model.**
   - `AppArea.Preferences` ("The Preferences screen (PREF-1)").
   - `MainWindowViewModel` takes `LocalPreferencesService` and a new `PreferencesViewModel` and exposes `Preferences`. Update every caller (tests, the DI factory at ~86).
   - `IsPreferencesShown`, joining `ActiveArea`'s `NotifyPropertyChangedFor` list.
   - `ShowPreferencesCommand` works signed in or out.
   - `LeaveProcessing()` also leaves Preferences.
   - Sign-out leaves Preferences showing (it needs no sign-in).
   - Filter panel:
     - in the constructor, `Search.Filters.IsOpen = Current.FilterPanelOpen`;
     - on `Search.Filters` `IsOpen` changes, call `Update(p => p with { FilterPanelOpen = value })` only while `IsSearchNarrow` is false.
     - A narrow start (the view closes the panel) and the overlay used while narrow are never saved. Widening restores the panel to the person's own choice, which is saved again unchanged.
   - `ToggleThemeCommand(bool shownDark)` calls `Update(p => p with { Theme = ThemeToggle.Next(shownDark) })`. `ThemeToggle` is a new static class in `Preferences/`, where `Next(true)` is Light and `Next(false)` is Dark.

7. **`PreferencesViewModel`** (new, `Scrinium.Client/ViewModels/`, registered transient).
   - Constructor: `(LocalPreferencesService preferences, IOptions<ScriniumClientOptions> options)`.
   - Bindable, two-way. Each setter calls `Update`, and each value refreshes on `Changed`, so the top bar toggle updates an open screen:
     - `IsThemeSystem`, `IsThemeLight`, `IsThemeDark` (for three RadioButtons);
     - `DefaultSortField`. Choosing a field sets its `SearchSortFieldOption.DefaultDescending`, like the search box;
     - `DefaultSortDescending` (read-only), `CanReverseDefaultSort` (false for Relevance), `ReverseDefaultSortCommand`, and `DefaultSortDescription` (`SearchSortMapping.Describe`);
     - `IsViewList`, `IsViewTable`, `IsViewGrid`;
     - `DefaultZoom` with `ZoomChoices`, a list of `ViewerZoomChoice(ViewerZoom Zoom, string Label)` (a new record) with the labels "Fit width", "Fit page" and "100%".
   - `ResetCommand` calls `Update(_ => LocalPreferences.Default)`.
   - `FileLocation` holds the file's full path as text, for support.

8. **Applying the theme** (`Scrinium.Desktop`).
   - New static class `AppTheme`:
     - `ThemeVariant ToVariant(ThemePreference theme)` (pure; System is `ThemeVariant.Default`);
     - `void Apply(Application application, ThemePreference theme)`, which sets `application.RequestedThemeVariant`.
   - `MainWindow.axaml.cs`, when its data context becomes a `MainWindowViewModel`:
     - applies the current theme to `Application.Current` before the window is shown (the data context is set in the initializer, so there is no flash);
     - subscribes to `Changed` and unsubscribes on `Closed`.
   - The existing copying to floating windows stays. Their window-level value is `null` unless a live check set one, so they follow the application.
   - Headless tests that change the theme restore `Application.Current.RequestedThemeVariant = ThemeVariant.Default` in a `finally`. The headless app is shared between tests.

9. **Top bar** (`TopBar.axaml(.cs)`).
   - Add `ThemeToggleButton` (`ghost`, visible signed in or out) between `NotificationsButton` and `HelpButton`.
   - Its icon, tooltip and accessible name follow the theme shown, updated in code-behind on `ActualThemeVariantChanged` and once when attached:
     - in light: `WeatherNight`, "Switch to dark theme";
     - in dark: `WeatherSunny`, "Switch to light theme".
   - A click runs `ToggleThemeCommand` with `ActualThemeVariant == ThemeVariant.Dark`.

10. **Rail** (`NavRail.axaml`). Add `RailPreferences` in the bottom `StackPanel`, above `RailSettings`:
    - icon `AccountCogOutline` (the concept's Preferences icon), label "Preferences";
    - tooltip "Preferences: theme, default sort, viewer";
    - accessible name "Preferences";
    - `Classes.active="{Binding IsPreferencesShown}"`, `ShowPreferencesCommand`;
    - always visible and enabled.

    A headless test checks that the label's width fits the 64 px button. If it doesn't, stop and ask; don't shrink the font or shorten the label on your own.

11. **Preferences screen** (new `Views/Preferences/PreferencesView.axaml(.cs)`, data context `PreferencesViewModel`).
    - Shown by the main window in place of the dock when `IsPreferencesShown`, the way Settings is. Escape leaves it.
    - Layout: a scrolling page with the heading "Preferences" and cards (`Border.card`), at most 720 px wide, left-aligned with the page margin Settings uses.
    - **Appearance:** "Theme" with three RadioButtons in one group: `ThemeSystemOption` "Match system", `ThemeLightOption` "Light", `ThemeDarkOption` "Dark". The muted note: "The sun or moon button in the top bar switches between light and dark."
    - **Search:**
      - "Default sort": `DefaultSortBox`, bound to `SearchSortFieldOption.All`, beside `DefaultSortDirectionButton`. That button copies the search screen's `SortDirectionButton`: the same icons and the "Reverse order (now …)" name, disabled for Relevance. Muted note: `DefaultSortDescription`, then " · Used when the app starts and after signing in."
      - "Results view": three toggle-styled RadioButtons `DefaultViewList`, `DefaultViewTable` and `DefaultViewGrid`, with the same icons and accessible names as UI-30's view buttons. They show and set the same value as the search screen.
    - **Documents:** "Default zoom": `DefaultZoomBox` over `ZoomChoices`. Muted note: "For documents you open next."
    - **More** (planned, UI-28): disabled rows `PreferencesNotificationsRow` and `PreferencesSavedSearchesRow`, with `views:Planned.Feature` set to `PlannedFeatures.PreferencesNotifications` and `.PreferencesSavedSearches`.
    - **Footer:** `ResetPreferencesButton` ("Reset to defaults", `outline`), and a muted line "Kept on this computer in" followed by `FileLocation` (selectable text).
    - Every control has an accessible name.

12. **Settings and planned parts.**
    - Remove the PERSONAL label and `NavPreferences`, `NavNotifications` and `NavSavedSearches` from `SettingsView.axaml`, and update its header comment.
    - In `PlannedFeatures`:
      - remove `SettingsPreferences`;
      - rename `SettingsNotifications` to `PreferencesNotifications` and `SettingsSavedSearches` to `PreferencesSavedSearches` (same texts and items, comments "Preferences: …");
      - update `All`.
    - Update `PlannedFeaturesTests`, `MainWindowTests.Planned.cs` and the `planned` live check (`PlannedCheck`) for the new places. Nothing is weakened: the shipped entry is covered by the new tests below.
    - `KeyboardShortcuts`: change the Esc line to "Leave Processing, Admin or Preferences".

13. **Docs.**
    - `docs/ARCHITECTURE.md`: replace the row "Preferences on the server, layout on the machine" with **"Preferences on the machine"** (decision 1's reasons, roaming left to LATER-3, built by PREF-1). Move it into "Decisions (and why)" as that section's rule says for shipped items.
    - `PLAN.md`:
      - add to LATER-3: "Decide how the web client keeps preferences (in the browser, or server-side ones for both clients); the desktop keeps them in a file on the machine (PREF-1)";
      - move PREF-1 to `docs/HISTORY.md`, and update **Current focus**.

**Done when:**
- **Client:**
  - `JsonFileLocalPreferencesStoreTests`:
    - a round trip of every field;
    - UI-30's one-field file loads, with the other fields at their defaults;
    - per-field fallback: `{"theme":"Neon","view":"Grid"}` gives Grid and System;
    - `"1"` and `1` are rejected for an enum, and `"true"` for a bool;
    - unknown properties are ignored;
    - a non-object root gives all defaults;
    - Relevance with `defaultSortDescending: true` loads as ascending;
    - UI-30's existing cases still pass unchanged.
  - `LocalPreferencesServiceTests` (Moq store):
    - it loads once;
    - `Update` raises `Changed` once with both values;
    - an equal update raises nothing and saves nothing;
    - the saved value is the latest, and two updates made while the first save is held (a `TaskCompletionSource`) end with the second value written last, with no overlapping write;
    - it normalizes the Relevance direction;
    - a null `change` throws.
  - `PreferencesViewModelTests`:
    - each control's setter updates the service;
    - a field chosen sets its default direction;
    - reverse is disabled for Relevance;
    - an outside change (the toggle) refreshes the theme bools;
    - Reset restores `LocalPreferences.Default`;
    - `FileLocation` is the options' path.
  - `SearchViewModelTests`:
    - the start sort comes from the default;
    - a new default searches once and shows its sort;
    - session sort changes don't call `Update`;
    - `Clear` restores the default sort;
    - a view change from the service switches the view without a search;
    - UI-30's view tests now use the service.
  - `DocumentWorkspaceViewModelTests`:
    - a new document starts at each `ViewerZoom`;
    - an open document keeps its zoom after the default changes;
    - the inspector starts from the preference, and a toggle saves it.
  - `MainWindowViewModelTests`:
    - the filter panel starts from the preference;
    - a toggle saves it, but not while `IsSearchNarrow`;
    - `ToggleThemeCommand(true)` gives Light and `(false)` gives Dark;
    - `ShowPreferencesCommand` works signed out;
    - `LeaveProcessing` leaves Preferences.
  - `ZoomOption.For` (all three values, undefined) and `ThemeToggle.Next` are tested.
  - `ClientServiceCollectionExtensionsTests` resolve the service as a singleton and `PreferencesViewModel`.
  - `PlannedFeaturesTests` are updated.
- **Desktop** (`MainWindowTests.Preferences.cs`, real clicks):
  - `RailPreferences` is visible and works for a signed-out user and a non-admin. Clicking it shows the screen and marks the rail entry active, and Escape returns to the search. Its label fits.
  - Clicking `ThemeDarkOption` makes the main window's `ActualThemeVariant` Dark, and a Help dialog opened then is dark too. `ThemeSystemOption` gives `ThemeVariant.Default` at the application.
  - `ThemeToggleButton`: from light, one click gives Dark with the tooltip "Switch to light theme", and a second click gives Light. The screen's radio buttons follow.
  - Choosing Title in `DefaultSortBox` while results show sends one search with `title_asc` (Moq verifies it).
  - `DefaultViewGrid` switches the search screen to the grid.
  - Settings has no `NavPreferences`, `NavNotifications` or `NavSavedSearches`, and the two planned rows show on the Preferences screen with their tooltips.
  - `AppTheme.ToVariant` is tested for all three values.
  - Screenshots (`ViewCapture.SavePng`) of the Preferences screen in light and dark, and of the top bar with the toggle in both.
- **Live check:** a new `-Only preferences` check (`PreferencesCheck`, registered in `Program.Checks`) uses a preferences file in a temporary folder and never the real one. Against the stack it:
  - uploads two documents with known titles;
  - opens Preferences from the rail and picks Dark (the window is dark), then saves `preferences-dark`;
  - clicks the top bar toggle (the window is light), then saves `preferences-light`;
  - sets the default sort to Title (A to Z) and the default zoom to Fit page;
  - goes back to the search and checks the visible titles are in title order;
  - closes the filter panel, opens a document and opens its inspector;
  - closes the window, opens a new one on the same file, and checks that the theme is Light, the sort is Title A to Z, the filter panel is closed, and a document opens at Fit page with the inspector open;
  - restores the application theme to `Default` at the end.

  The agent runs the whole live check and looks at every screenshot.
- Planned parts: `SettingsPreferences` is gone, the two moved entries show on the Preferences screen, and the live check's plan-id guard passes.
- The definition of done in AGENTS.md passes. No container tests are needed: nothing touches persistence, the outbox, OpenSearch or blob storage.
- Linux: no Windows-only code. The theme follows Avalonia's platform theme on Linux under Match system. The user checks it by hand (XPLAT-1).
- `PLAN.md` and `docs/ARCHITECTURE.md` are updated as in change 13.

**Files:**
- Client:
  - `Preferences/`: `LocalPreferences`, `JsonFileLocalPreferencesStore`, new `ThemePreference`, `LocalPreferencesService`, `LocalPreferencesChangedEventArgs`, `ThemeToggle`;
  - `Viewing/`: new `ViewerZoom`, and `ZoomOption`;
  - `ViewModels/`: `SearchViewModel`, `DocumentWorkspaceViewModel`, `DocumentViewModel`, `MainWindowViewModel`, `AppArea`, new `PreferencesViewModel` and `ViewerZoomChoice`;
  - `Planned/PlannedFeatures.cs`, `Help/KeyboardShortcuts.cs`, `ClientServiceCollectionExtensions.cs`.
- Desktop:
  - new `AppTheme.cs` and `Views/Preferences/PreferencesView.axaml(.cs)`;
  - `Views/MainWindow.axaml(.cs)`, `Views/Shell/NavRail.axaml`, `Views/Shell/TopBar.axaml(.cs)`, `Views/Settings/SettingsView.axaml`.
- LiveCheck: new `Checks/PreferencesCheck.cs`, plus `Program.cs` and `Checks/PlannedCheck.cs`.
- Tests: those named in **Done when**, and both `TestPreferences` helpers, which now build a `LocalPreferencesService` over a Moq store.
- Docs: `docs/ARCHITECTURE.md`, `PLAN.md`, `docs/HISTORY.md`.

More than 5 files: one feature across the client, the desktop and the live check, in one session as the user asked.

**Out of scope:**
- Any server API, table or migration for preferences, and roaming between machines (LATER-3 decides for the web).
- Window size and position, dock layout and open tabs across restarts (UI-19's "later").
- The dashboard layout (UI-23) and notification settings (NOTIFY-1).
- Saved-search management (SEARCH-18).
- A keyboard shortcut for the theme.
- More zoom levels as defaults.
- Per-Scrinium-user files on a shared OS account.
- Watching the file for changes made by another running copy.
- No new packages.