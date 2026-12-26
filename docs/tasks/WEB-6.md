# WEB-6: Browser live check, web wording, upload warning

**PLAN item:** Backlog §6 "Later": WEB-6, sixth slice of [LATER-3](LATER-3.md). **Blocked by:** WEB-5, and the user's approval of `Microsoft.Playwright`. **Status:** draft, for the user's review. Written 2026-12-24.

**Goal:** Agents can verify the web app without the user, and the app says nothing in a browser that is only true on the desktop.

There is no patch for this slice. Playwright for .NET driving the installed Edge was tried and works. The rest is ordinary code.

## 1. Browser live check

**New** `src/Scrinium.Web.LiveCheck` (console program, like `Scrinium.Desktop.LiveCheck`; not a test project) and `docker/web-live-check.ps1`.

- Package `Microsoft.Playwright` 1.66.1, pinned, in this project only. Start the browser with `Channel = "msedge"`, so nothing is downloaded. Add it to `third-party/README.md` under "Used but not distributed".
- The script checks that the dev stack, API, Worker, processing worker and web host answer, and that `wasm-tools` is installed. It takes `-Only <check>` and exits 0, 1 or 2 like `ui-live-check.ps1`. It prints `PASS` or `FAIL` per check and writes screenshots.
- The app is a canvas, so checks can't find its controls by name. Drive it with keys where possible, otherwise with clicks at fixed places in a 1440 × 900 window. Check results through what the page does expose:
  - `/bff/session` and the requests the page makes (`page.Response`),
  - the iframe: its text layer, marks and `contentWindow.scriniumLoadId`, and its `clip-path`,
  - the console: any Content-Security-Policy error fails the check.
- Sign in with `/bff/login`, then `#username`, `#password` and `#kc-login`. Wait for `canvas`.

| Check | Shows that |
|---|---|
| `sign-in` | The session names the user, and storage and cookies visible to scripts hold no token |
| `search-open` | Ctrl+K, a word, Enter: a search request with 200; opening the result shows the page with a find mark |
| `tabs` | Alt+Page Up, Alt+Page Down and Alt+W work; the page keeps its load id across tab switches |
| `overlay` | With the Help menu's About dialog open the iframe has a hole; Escape removes it |
| `upload` | A fresh synthetic PDF of 35 MB is accepted (202) |
| `panels` | Details opened as a flyout cuts a hole in the iframe; a click in the page closes it and removes the hole; pinned, the iframe is narrower and has no hole; the load id never changes |
| `sign-out` | `/api/me` gives 401 afterwards |

## 2. Web wording

- **Keyboard shortcuts.** `KeyboardShortcuts.GroupsFor(bool browser)` replaces the static list. In a browser the tab keys are only "Alt+Page Down", "Alt+Page Up" and "Alt+W". `HelpViewModel` passes `OperatingSystem.IsBrowser()`. UI-31 (2026-12-26) added keys a browser may keep for itself, such as Ctrl+1 to Ctrl+5, Ctrl+U, Ctrl+G, F6 and F7: check each one in the browsers and leave out or replace those that never reach the app. Ctrl+W and Ctrl+Tab stay the browser's.
- **Preferences.** The screen says "Kept on this computer in" and a path. Add `string Location { get; }` to `ILocalPreferencesStore`: the file's full path on the desktop, "this browser" in the browser. `PreferencesViewModel` gives the whole text: "Kept on this computer in <path>" or "Kept in this browser". It no longer reads the path from the options.
- Look through the app in the browser for other text that names the computer, a window or a file on disk, and fix it the same way.

## 3. Warning before an upload is lost

Closing the tab ends running uploads. While `UploadViewModel.ActiveCount` is above 0 the page handles `beforeunload`, so the browser asks before it leaves. Add and remove the handler as the count changes; a handler that is always there slows down going back in Firefox. Put the function into `pages.js` and `PageInterop`.

## Done when

- `.\docker\web-live-check.ps1` passes, and its screenshots were looked at.
- Client tests: both shortcut lists, both location texts. Desktop tests: the Preferences screen still shows the path.
- The upload warning was seen to appear during an upload and not after it (Playwright's `page.Dialog` event, in the `upload` check).
- `AGENTS.md`: the command, and a row in "Copy these files". `docker/README.md`: how to run it.
- Definition of done in AGENTS.md passes. Container tests aren't needed.
- LATER-3 moves to `docs/HISTORY.md`, and `docs/tasks/web/` is deleted.

## Watch out

- UI-36 also changes `ILocalPreferencesStore`. Keep both changes.
- The first start downloads about 14 MB (more in a Debug build) and compiles it. Allow 30 seconds for `canvas`.

## Out of scope

Running the check in Firefox or WebKit, phones and tablets, accessibility work.

## Decided during build

_Filled in by the implementing session._
