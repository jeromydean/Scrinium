# WEB-5: The app in the browser

**PLAN item:** Backlog §6 "Later": WEB-5, fifth slice of [LATER-3](LATER-3.md). **Blocked by:** WEB-4, and the user's decision on D16, packages, fonts and workload (LATER-3, "Decide first"). **Status:** draft, for the user's review. Written 2026-12-24.

**Goal:** http://localhost:5280 shows the real app: sign in, search, open documents in tabs and side by side, upload.

## Before you start

Check `dotnet workload list`. It must show `wasm-tools`. If it doesn't, ask the user to run `dotnet workload install wasm-tools` (it needs an administrator). **Without it the solution still builds without an error, but the app never starts:** `dotnet.native.wasm` is then about 3 MB instead of 10 MB.

## Build it

1. `git apply docs/tasks/web/WEB-5.patch` (see LATER-3, "The code is supplied"). It also deletes the placeholder page.
2. Copy `src/Scrinium.UI/Assets/scrinium.ico` to `src/Scrinium.Browser/wwwroot/favicon.ico`.
3. Put the fonts into `src/Scrinium.Browser/wwwroot/fonts/` and check their SHA-256:

| File | From | SHA-256 |
|---|---|---|
| `NotoSansSC-Regular.otf` | [noto-cjk](https://github.com/notofonts/noto-cjk) `Sans/SubsetOTF/SC` | `faa6c9df652116dde789d351359f3d7e5d2285a2b2a1f04a2d7244df706d5ea9` |
| `NotoSansKR-Regular.otf` | noto-cjk `Sans/SubsetOTF/KR` | `69975a0ac8472717870aefeab0a4d52739308d90856b9955313b2ad5e0148d68` |
| `NotoSansArabic-Regular.ttf` | [notofonts.github.io](https://github.com/notofonts/notofonts.github.io) `fonts/NotoSansArabic/hinted/ttf` | `bdff3e5659d67e67def05b33f749683b9376ae819d65d3dd62ac4640b3aaef48` |
| `NotoSansHebrew-Regular.ttf` | same, `NotoSansHebrew` | `cdefaf8efd47045f6820928eba84db5bed7557539328952b5f828315485e02ee` |
| `NotoSansThai-Regular.ttf` | same, `NotoSansThai` | `61cf814eec46b294d6ea4401ac295d0cecd5207bd2331dcc5a15e7301d30ee44` |
| `NotoSansDevanagari-Regular.ttf` | same, `NotoSansDevanagari` | `4e3c66638958c3e2ab5d37f47a8deb89fffeb7be9985c665a519bbc7ba762313` |

A different hash means a newer release. It is fine if the check with the test documents below still works.

## What is in the patch

- **`Scrinium.Browser`**
  - `Program` builds the services and starts the app. The page's address is the API's address.
  - `FramePageSurface` places an iframe over a stand-in control and follows its layout.
  - `HostAuthenticationService` and `HostSessionHandler` use the host's session. A 401 ends it in the app, as on the desktop.
  - `BrowserPreferencesStore` keeps preferences in local storage.
  - `WebFontCollection` downloads a font the first time a character needs it. The canvas can't use the computer's fonts.
- **`Scrinium.UI`**
  - `App` shows a `ShellView` with overlay dialogs when there are no windows.
  - `PageOverlays` finds what lies over a page. It is in the shared library so headless tests can cover it.
- **`Scrinium.Client`**: `AddScriniumClientCore` registers what both programs share. `AddScriniumClient` adds the desktop's tokens, preferences file and notices folder.
- **`Scrinium.Web`** serves the browser project's files.

## Also change

- `AGENTS.md`: the approved packages, the workload, and how to run the web app. `README.md`: the project row and the "Frontend" line. `docker/README.md`: running it.
- `docs/ARCHITECTURE.md`: D16 as decided by the user, with the accessibility limit, plus the decisions in LATER-3. `docs/ARCHITECTURE_REVIEW.md`: D16's row.
- `third-party/README.md`: `Avalonia.Browser`, `Avalonia.Fonts.Inter` with Inter (`inter-font.txt`) and the Noto fonts (`noto-fonts.txt`) under "Shipped with Scrinium.Web".

## Done when

- Tests: the policy allows the served page's import map (`Get_TheApp_SendsAPolicyThatAllowsItsImportMap`); `PageOverlaysTests`; all existing tests.
- In Edge or Chrome and in Firefox, against the dev stack, with screenshots looked at:
  - Sign in, search, open a result: the page shows with its find marks.
  - Open the account menu and About over the page: both are fully visible.
  - Open a second document beside the first and drag a tab: neither page loads again.
  - Upload with the button and by dropping a file, one of them over 30 MB.
  - A document whose title has Chinese, Arabic and Cyrillic characters shows them in the results.
  - Sign out.
- The browser's console shows no Content-Security-Policy errors. Firefox and Safari log one harmless `window-management` permission error at start.
- `dotnet publish src/Scrinium.Web -c Release` from a clean `obj` gives 0 warnings, and the published app starts.
- Definition of done in AGENTS.md passes. Container tests aren't needed.

## Watch out

- **Don't turn on trimming or AOT.** With trimming the app starts, but searches find nothing and nothing says why.
- After changing publish settings, delete `src/Scrinium.Browser/obj`. Old linked files give "mono runtime and class libraries are out of sync" from a publish that looked clean.
- `WebFontCollection` must be created inside `ConfigureFonts`; earlier, Avalonia's platform isn't there yet. Don't use `$Default` in the default font family: it calls itself without end.
- Don't move an iframe in the document, and don't link the viewer's files into `wwwroot` (LATER-3, "Tried and rejected").
- Stop a running host before building, or its files are locked.
- Pages and Details are `Popup`s over the page (UI-38). `PageOverlays` cuts the hole for them through `OverlayPopupHost`; cover it with a test. Each popup is 16 px wider than its panel, for the shadow. A press in the iframe must reach the app as the `pointer` message. The three pins are part of `LocalPreferences`, which `BrowserPreferencesStore` saves whole.
- `NativeKeyboard` (UI-38) is Windows only and does nothing in the browser. Check that typing in the title works after a click in the iframe, which can keep the keyboard focus the same way.
- `Scrinium.Desktop` sets `AllowUnsafeBlocks` for `NativeKeyboard`'s `LibraryImport`; `Scrinium.UI` needs it only if that file moves there.

## Out of scope

The automated browser check and web wording (WEB-6), phones and tablets, Safari on a Mac.

## Decided during build

_Filled in by the implementing session._
