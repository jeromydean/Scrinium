# WEB-2: The app as one view, dialogs through a presenter

**PLAN item:** Backlog §6 "Later": WEB-2, second slice of [LATER-3](LATER-3.md). **Blocked by:** WEB-1. **Status:** draft, for the user's review. Written 2026-12-24.

**Goal:** The whole app is a `ShellView` that a window or a browser page can show, and its dialogs don't need windows. On the desktop only the new tab keys are visible.

**Start with** `git apply docs/tasks/web/WEB-2.patch` (see LATER-3, "The code is supplied"). It holds all code and test changes of this slice, still inside `Scrinium.Desktop`.

## What changes

**Shell**

- **New** `Views/ShellView.axaml(.cs)`: the content and code-behind of `MainWindow`, moved as they are.
- `MainWindow` holds a `ShellView`, maximizes on small screens, and calls `Shell.Shutdown()` when it closes. It passes `PageSurfaces`, `DockFactory` and `DockSync` through.
- The static helpers move to `ShellView`: `IsNearEnd`, `ShouldMaximize`, `TabGestureOf`, `IsFocusSearchGesture`, `FloatingWindowTitle`.
- Styles for `Window` that the app's content needs now also match `ShellView`. `$parent[Window]` bindings become `$parent[views:ShellView]`.
- **The key handler is attached to the top level**, not to the shell. When nothing has the focus, keys reach only the top level.

**Dialogs**

- "My account", "About Scrinium" and "Keyboard shortcuts" become `DialogView`s, named `AccountDialog`, `AboutDialog` and `KeyboardShortcutsDialog`.
- `IDialogPresenter` shows them: `WindowDialogPresenter` as a modal window (the default), `OverlayDialogPresenter` in the shell's `DialogHost`. Nothing uses the overlay until WEB-5; its tests are here.
- **Escape is handled on the dialog's window as well as in the dialog.** Without that, Escape does nothing while no control in the dialog has the focus. An existing test caught this.

**Keys**

- Alt+W closes the document tab, Alt+Page Down and Alt+Page Up go to the next and previous tab. The old keys stay. The Keyboard shortcuts dialog lists both.

## Done when

- Tests: the new keys (`TabGestureOf_Keys_MapsOnlyTheTabShortcuts`); `OverlayDialogPresenterTests` for showing, Escape and replacing a dialog; every existing desktop test.
- `.\docker\ui-live-check.ps1` passes. Look at the screenshots of `help`, `account` and `shell`.
- Definition of done in AGENTS.md passes. Container tests aren't needed.
- `docs/ARCHITECTURE.md`: the client section names `ShellView` as the shell. The "Copy these files" table in AGENTS.md points to `ShellView.axaml`.

## Watch out

- In tests a dialog is `window.OwnedWindows[0]`, and its **`Content`** is the dialog type.
- Name scopes: controls of the shell are found with `NamedControlFinder`, not with `FindControl` on the window.
- UI-36 (toasts) also changes `MainWindow` and `App`. Whichever comes second must put its popup in `ShellView`.
- UI-38 changed `MainWindowViewModel`'s rail command, `KeyboardShortcuts.cs`, `SearchView.axaml.cs` and desktop tests the patch also changes. Clicks elsewhere are seen by `OutsidePressWatcher`, a class handler for every `TopLevel`, so it needs no change for the `ShellView`; check it there. The Escape that closes a flyout is a bubbling handler in `MainWindow` (`OnUnhandledKeyDown`) and must move to the `ShellView`.

## Out of scope

Moving files between projects, new dialogs, changing how floating document windows work.

## Decided during build

_Filled in by the implementing session._
