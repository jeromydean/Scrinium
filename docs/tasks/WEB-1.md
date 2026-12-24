# WEB-1: Page drawing behind an interface

**PLAN item:** Backlog §6 "Later": WEB-1, first slice of [LATER-3](LATER-3.md). **Status:** draft, for the user's review. Written 2026-12-24.

**Goal:** `PdfPageView` no longer knows how a page is drawn. It asks an `IPageSurface`, and the desktop's surface is the web view used today. Nothing visible changes.

**Why:** the browser can't use `NativeWebView` (LATER-3, decisions 2 and 3).

**Start with** `git apply docs/tasks/web/WEB-1.patch` (see LATER-3, "The code is supplied"). It holds all code and test changes of this slice.

## What changes

All in `Scrinium.Desktop`; the project split comes in WEB-3.

- **New** `Viewer/IPageSurface.cs`: load pdf.js, show a page, change the view, clear, answer an asset request, release; events `Loaded` and `MessageReceived`; the control that takes the page's place.
- **New** `Viewer/IPageSurfaceFactory.cs`: `Create(bool keepAlive)`.
- **New** `Viewer/NativePageSurface.cs` and its factory: the web view code moved out of `PdfPageView`, including the navigation lock, asset reading and the reparenting scope that keeps a page alive between tabs (DOCK-1).
- `PdfPageView.Surfaces` replaces `WebViewFactory`. **`null` shows the placeholder.** That is now the default, so tests and headless live checks no longer have to switch the web view off.
- `MainWindow.PageSurfaces` replaces `PageWebViewFactory` and hands the factory to the preview and the document tabs. `App` sets it from the container **before** the data context, because the views create their pages when they get it.
- `Program` registers `NativePageSurfaceFactory`.
- The live check's real window sets `PageSurfaces` itself.

## Done when

- `PdfPageView`, `SearchView`, `DocumentTabView` and `MainWindow` don't mention `NativeWebView`.
- All existing desktop tests pass. `PdfPageViewTests` covers the navigation lock and asset reading on `NativePageSurface`.
- `.\docker\ui-live-check.ps1` passes.
- `.\docker\ui-live-check.ps1 -RealWindow` passes. It moves the system mouse, so tell the user before running it. `docking-webview` matters most: the proof ran `viewer-webview` in a real window, but not this check.
- Definition of done in AGENTS.md passes. Container tests aren't needed.
- `docs/ARCHITECTURE.md` names `IPageSurface` where it describes `PdfPageView`.

## Out of scope

Moving files between projects, `viewer.html` and `viewer.js`, anything for the browser.

## Watch out

- UI-38 changed `DocumentTabView.axaml.cs`, `SearchView.axaml.cs`, `PdfPageView.cs` and the live check `PreferencesCheck.cs` after the patch was made, so parts must be applied by hand. The `pointer` message (`PagePressed`) must come through `IPageSurface.MessageReceived`, like `key:`. `PdfPageView.ReceiveMessage` handles all messages; tests call it.
- `NativeKeyboard` (UI-38) takes the keyboard back from the native web view. It stays with the desktop, next to `NativePageSurface`.

## Decided during build

_Filled in by the implementing session._
