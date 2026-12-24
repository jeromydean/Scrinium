# LATER-3: The same client in the browser (WebAssembly)

**PLAN item:** Backlog §6 "Later": LATER-3, built as WEB-1 to WEB-6. **Status:** draft, for the user's review. Written 2026-12-24.

**Goal:** People open Scrinium in a browser and get the same app as on the desktop: the same views and view models, compiled to WebAssembly, without a second UI to maintain.

This is the overview: the decision, the design and the proof. Each slice has its own spec and is implemented on its own.

## Decide first (the user)

**D16, the web client technology.** Recommendation: **Avalonia in the browser**, for sighted keyboard and mouse users on desktop computers. It works, and it reuses all of the client. The price is accessibility:

- Avalonia draws to a canvas. Its [accessibility support in the browser](https://docs.avaloniaui.net/docs/app-development/accessibility) is partial, and [screen readers not reading it](https://github.com/AvaloniaUI/Avalonia/issues/15453) has been open since 2024. Browser find, text selection and page zoom don't work on the app's own parts either. They do work on the PDF page.
- A customer that requires WCAG or Section 508 for its web client can't be served with it. If that is a likely customer, choose a native web UI (e.g. Blazor over `Scrinium.Client`) and drop WEB-2, WEB-3 and WEB-5. WEB-4 is needed either way.

**Also needs the user's yes:**

| What | Where | Slice |
|---|---|---|
| `Avalonia.Browser` 12.2.2, `Avalonia.Fonts.Inter` 12.2.2 (MIT; the Inter font is OFL-1.1) | `Scrinium.Browser` | WEB-5 |
| `Yarp.ReverseProxy` 2.3.0 (MIT) | `Scrinium.Web` | WEB-4 |
| `Microsoft.AspNetCore.Authentication.OpenIdConnect` 10.0.16 (MIT) | `Scrinium.Web` | WEB-4 |
| `Microsoft.Bcl.Cryptography` 10.0.16 (MIT), pinned: the package above brings 10.0.2, which has CVE-2026-128145 and fails the build (NU1903) | `Scrinium.Web` | WEB-4 |
| Six Noto fonts (OFL-1.1, 13.5 MB in the repository) | `Scrinium.Browser` | WEB-5 |
| The .NET workload `wasm-tools`, installed on each development machine and in CI | machine | WEB-5 |
| `Microsoft.Playwright` 1.66.1 (MIT), using the installed Edge | check tool, not shipped | WEB-6 |

Optional: `Duende.AccessTokenManagement.OpenIdConnect` (Apache-2.0) could replace the hand-written token renewal in WEB-4 (`SessionTokens`, about 130 lines). It was not tried. The specs use our own code, which was.

## Design

```
Browser                            Scrinium.Web (ASP.NET Core)              Scrinium.API
  Scrinium.Browser (WASM)   ──────▶  /            the app's files
    Scrinium.UI views                /viewer      viewer.html, pdf.js
    Scrinium.Client          cookie  /bff/*       sign-in, sign-out, session ──▶ Keycloak
    iframe: viewer.html     ──────▶  /api/*       adds the access token      ──▶ /api/*
```

| Project | What it is |
|---|---|
| `Scrinium.UI` (new library) | Everything `Scrinium.Desktop` is today, except its entry point and what needs a native window |
| `Scrinium.Desktop` | The desktop program: entry point, web view page surface, sign-in dialog. Same name and settings, so scripts and shortcuts keep working |
| `Scrinium.Browser` (new) | The browser program: entry point, iframe page surface, session, browser preferences, fonts |
| `Scrinium.Web` (new) | The web host: serves the app, signs in, keeps tokens, passes calls to the API |

## Decisions already made (don't revisit)

By the user, 2026-12-22 (was SEC-11): sign-in goes through a backend-for-frontend. The host keeps the tokens; the browser gets an HttpOnly, Secure, SameSite cookie, with CSRF protection.

Settled by the proof:

1. **One origin.** The app calls only its own host, which passes `/api` on. So the API needs no CORS, and the Content-Security-Policy can be `connect-src 'self'`.
2. **Pages are drawn in our own iframe over the canvas**, not with Avalonia's browser web view. That one relies on `eval`, which `viewer.html`'s policy blocks, and it swallows the error.
3. **An iframe never moves in the document**, because moving reloads it. It is placed over a stand-in control, and holes are cut in it where the app draws menus, dialogs or drag guides.
4. **Dialogs are views, shown by a presenter:** a window on the desktop, an overlay in the browser. Avalonia can't create windows there.
5. **Alt+W, Alt+Page Down and Alt+Page Up** also close and switch tabs, on both platforms. Browsers keep Ctrl+W, Ctrl+F4 and Ctrl+Tab for themselves.
6. **Published untrimmed, without AOT** (evidence below).
7. **Preferences stay on the machine** (PREF-1): in the browser, in its local storage. They hold nothing secret or personal.
8. **The host is one instance with sessions in memory.** Restarting it signs people out. More than that is WEB-7.

## Slices

Do them in order. Each leaves the whole solution building, tested and usable.

| Slice | Result |
|---|---|
| [WEB-1](WEB-1.md) | Page drawing behind an interface. Nothing visible changes |
| [WEB-2](WEB-2.md) | The app is one view, dialogs go through a presenter, new tab keys |
| [WEB-3](WEB-3.md) | `Scrinium.UI` split out of `Scrinium.Desktop` |
| [WEB-4](WEB-4.md) | `Scrinium.Web`: sign-in, sessions, API proxy, with a placeholder page |
| [WEB-5](WEB-5.md) | `Scrinium.Browser`: the app runs in the browser |
| [WEB-6](WEB-6.md) | Browser live check, wording for the web, warning before an upload is lost |
| WEB-7 (needs a spec) | Production: TLS and proxies in front, several instances, container image |

**The code is supplied.** `docs/tasks/web/` holds a patch per slice (a script for WEB-3), made against commit `a6f8c50`. UI-38 (panels that open when needed) came later and changed files that WEB-1 and WEB-2 patch; see their "Watch out". They were applied in order to a fresh clone, which then built with 0 warnings under the repository's own rules and passed the tests. The slices touch more than the usual five files because of that. How to use a patch:

```powershell
git apply --check docs/tasks/web/WEB-1.patch   # says nothing when it fits
git apply docs/tasks/web/WEB-1.patch
```

If the code has moved on and the patch no longer fits, run `git apply --reject`, finish the `*.rej` files by hand, and delete them. Keep the design. Read what you applied: you are responsible for it, and the Definition of done applies as always.

## Proof

Run in scratch projects on 2026-12-24 against a separate dev stack.

| Question | Result |
|---|---|
| Does the refactoring keep the desktop working? | All desktop tests pass after WEB-1 (648), WEB-2 (655, with the new ones), WEB-4 on top of WEB-3 (655) and WEB-5 (658). On the final code the live checks `help`, `document-tabs`, `side-by-side` and `shell` pass, and so does `viewer-webview` in a real window with the real WebView2. **Not run:** the other live checks, and `docking-webview`, which takes over the mouse; WEB-1 to WEB-3 ask for them |
| Does the app run in browsers? | Edge, Firefox 162 and WebKit 27.2: sign-in, search, a document with find marks, menus over the page, file picker, tab keys. No policy violations. The supplied code was run once more in Edge; Firefox and WebKit ran the version before the last renames |
| Do docking and pages work? | Tab menu, side by side, dragging with guides: the page keeps its load id, so it isn't loaded again |
| Do uploads work? | Picker and drag and drop, with non-Latin file names; 45 MB in 2 s |
| Do tokens stay on the host and renew once? | 24 parallel calls after expiry cause 1 renewal. Calls cancelled during a renewal don't lose the new token. With Keycloak paused: 503, then normal again |
| Are other sites kept out? | Calls without the app's header get 400, a sign-out from another site gets 400, and the cookie is dead after sign-out. The API never receives the cookie, or a client's own `Authorization` or `X-Forwarded-For` |
| How big is it? | 53 MB raw, 14 MB with Brotli; first drawing after about 3.3 s on a local network. Publishing takes about 100 s |
| Does it leak when idle? ([#22663](https://github.com/AvaloniaUI/Avalonia/issues/22663)) | No: steady at 5.3 MB of JavaScript heap over 50 s |

**Tried and rejected:**

| Option | Why not |
|---|---|
| Trimming | 8.3 MB, but searches silently find nothing, and Dock gives trim warnings |
| AOT | Needs trimming; 7 minutes to publish and 81 MB raw |
| The viewer's files as linked web assets of `Scrinium.Browser` | Served as empty 200 answers. The host serves them from its output folder |
| CORS and tokens in the browser | Against the 2026-12-22 decision and the [IETF guidance for browser apps](https://datatracker.ietf.org/doc/html/draft-ietf-oauth-browser-based-apps) |

## Known limits

- **Accessibility**, as above.
- **Phones and tablets are not supported:** Avalonia's on-screen keyboard handling has open problems ([#11662](https://github.com/AvaloniaUI/Avalonia/issues/11662), [#22654](https://github.com/AvaloniaUI/Avalonia/issues/22654)).
- **Safari on a Mac was not tested**, only WebKit on Windows, over HTTPS. Safari also needs HTTPS in development, for the Secure cookie.
- Characters outside Latin, Greek, Cyrillic, Chinese, Japanese, Korean, Arabic, Hebrew, Thai and Devanagari show as boxes in the app's own text. PDF pages are not affected.
- The page area is blank under an open dialog and under the guides while a tab is dragged.
- Uploads are held in memory by the browser before they are sent. That is fine at 50 MB; STOR-3 (about 2 GB) must send parts.

## Out of scope

A native web UI, offline use, installing as an app (PWA), phones and tablets, server-side preferences.
