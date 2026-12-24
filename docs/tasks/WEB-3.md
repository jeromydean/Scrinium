# WEB-3: Split `Scrinium.UI` out of `Scrinium.Desktop`

**PLAN item:** Backlog §6 "Later": WEB-3, third slice of [LATER-3](LATER-3.md). **Blocked by:** WEB-2. **Status:** draft, for the user's review. Written 2026-12-24. Approving this spec approves its file moves.

**Goal:** The Avalonia app is a library that the desktop and browser programs share. Behavior doesn't change.

**Do it with the script**, not by hand and not with a patch: it moves whatever is in the project on the day it runs.

```powershell
pwsh docs/tasks/web/WEB-3-split.ps1
dotnet format
dotnet build --nologo -v q --tl:off
```

## What the script does

1. Moves everything from `src/Scrinium.Desktop` to `src/Scrinium.UI`, except these files: `Program.cs`, `app.manifest`, `appsettings.json`, the project file, `Authentication/WebViewSignInFlow.cs`, `Viewer/NativePageSurface.cs` and `Viewer/NativePageSurfaceFactory.cs`.
2. Renames the moved namespaces to `Scrinium.UI.*` and the resource addresses to `avares://Scrinium.UI/`, here and in the live check and the tests.
3. Writes both project files. `Scrinium.UI` has no reference to `Avalonia.Desktop` or `Avalonia.Controls.WebView`.
4. Adds the project to the solution and to the desktop tests' references, and corrects the logo path in the design concept project.

If the desktop gained a file since then that needs `Avalonia.Desktop` or the web view, add it to `$stays` before running. If the build misses a `using`, add it. If packages were added to `Scrinium.Desktop.csproj` since then, put them into the right one of the two project files the script writes.

**The names:** the program stays `Scrinium.Desktop`, so `docker/linux-vm.ps1`, `Scrinium.slnLaunch` and the documented commands keep working. The library isn't called `Scrinium.App`, because that clashes with the class `App`.

## Also change

- `README.md`: a row for `src/Scrinium.UI` in the project table.
- `AGENTS.md`: the view paths in "Copy these files" (`src/Scrinium.UI/Views/…`). In the approved packages, `Dock.Avalonia` and `LiveChartsCore…` now belong to `Scrinium.UI`.
- `docs/ARCHITECTURE.md`: the client section and paths such as `Scrinium.Desktop/Styles/` and `Scrinium.Desktop/Viewer`.
- `third-party/README.md`: the pdf.js path (`src/Scrinium.UI/Viewer/pdfjs/VERSION`).
- The remaining mentions: `git grep "Scrinium.Desktop/\(Views\|Viewer\|Docking\|Styles\|Storage\|Assets\)"`, and the same with backslashes. Leave `docs/HISTORY.md` and `docs/tasks/` alone.

Then delete `docs/tasks/web/WEB-3-split.ps1`.

## Done when

- `src/Scrinium.UI` builds as `net10.0` with 0 warnings and references neither `Avalonia.Desktop` nor `Avalonia.Controls.WebView`.
- The same number of tests pass as before the split.
- `src/Scrinium.Desktop/bin/Debug/net10.0` holds `Scrinium.Desktop.exe`, `Viewer/`, `third-party/` and `appsettings.json`.
- `.\docker\ui-live-check.ps1` passes, also with `-RealWindow` (tell the user first, it moves the mouse).
- Definition of done in AGENTS.md passes. Container tests aren't needed.

## Out of scope

Any change to behavior, renaming the test projects, cleaning up while moving.

## Decided during build

_Filled in by the implementing session._
