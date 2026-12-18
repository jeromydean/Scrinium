# UI-3: Page viewer in the desktop client

**PLAN item:** Roadmap §1 "Desktop client (first usable version)", UI-3. **Status:** approved by the user (2026-12-17): pdf.js download and check-in approved; viewer inside `MainWindow` ("fine for now"); one task; Linux check deferred by the user (follow-up item in PLAN).

**Goal:** A signed-in user opens a search result and sees that sheet's page, drawn by the bundled pdf.js inside `Avalonia.Controls.WebView`. They flip through the bundle in order with buttons or keys, the next pages are already loaded, and they can go back to their results.

**Decisions already made (don't revisit):**
- **No server changes.** The client uses ASM-1's endpoints:
  - `GET /api/bundles/{bundleId}/sheets` → `{ bundleId, name, sheets: [{ sheetId, sequenceNumber }] }`, root first.
  - `GET /api/sheets/{sheetId}/renditions/page` → a single-page PDF.
  - 404 means "not there or not yours". For a rendition, a 404 can also mean "rendition not available" (RENDER-1 will re-render).
- **The client downloads the PDFs, not the web page.** `ScriniumApiClient` fetches each page with its authenticated `HttpClient`, and the bytes are handed to pdf.js through `InvokeScript`. So:
  - the access token never enters web content
  - the API needs no CORS
  - no local HTTP listener is needed (UI-4 avoided one on purpose)
  - the same way works on WebKitGTK and, later, WASM.
- **API client** (extend `IScriniumApiClient`/`ScriniumApiClient`; copy `SearchAsync` and its tests):
  - `GetBundleSheetsAsync(Guid bundleId, CancellationToken)` returns `BundleSheets(Guid BundleId, string Name, IReadOnlyList<BundleSheet> Sheets)`, with `BundleSheet(Guid SheetId, int SequenceNumber)`. These are the client's own DTOs in `Scrinium.Client/Api/`; don't reference `Scrinium.API`.
  - `GetPagePdfAsync(Guid sheetId, CancellationToken)` returns the bytes (`byte[]`). It refuses a response over 50 MB (the upload limit) with a `ScriniumApiException`.
  - Build paths from `Uri.EscapeDataString` values.
  - Errors use UI-2's `ScriniumApiException` messages. A rendition 404 gets its own sentence: "This page isn't available."
- **View model: `ViewerViewModel`** in `Scrinium.Client/ViewModels` (CommunityToolkit.Mvvm; no Avalonia reference; built from `IScriniumApiClient`).
  - **Opening:** `OpenAsync(Guid bundleId, Guid sheetId)` loads the sheet list and starts at `sheetId`. If that sheet is no longer in the bundle (it was moved), it starts at the root.
  - **Properties:**
    - `Title` (bundle name)
    - `PageLabel`: "Page 2 of 5"
    - `CurrentPdf`: `byte[]?`, `null` while loading or failed
    - `IsLoading`
    - `PageError` (sentence or `null`)
    - `CanGoPrevious`, `CanGoNext`
  - **Commands:** `PreviousCommand`, `NextCommand`, `FirstCommand`, `LastCommand`, `CloseCommand`.
  - **Prefetch:** after a page is shown, the next 3 pages and the previous 1 are fetched in the background, one at a time.
    - A small cache keeps at most 10 pages (least recently used goes first). A cached page is never fetched twice.
    - A failed page is retried only when the user returns to it.
  - **Stale answers:** opening another bundle or closing cancels outstanding fetches. An answer for an older bundle or page is dropped. Copy `SearchViewModel`'s generation counter.
  - **Errors:** a page that fails shows its `PageError`, and the user can still flip on. A failed sheet list shows the error, and nothing can be flipped.
- **Where it shows:** inside `MainWindow`. While the viewer is open it replaces the result list, and a "Back to results" button closes it; the search box and results keep their state. No second window.
  - **Opening:** double-click or Enter on a result row opens the viewer at that sheet.
  - **Keys:** Left/PageUp go back a page, Right/PageDown forward, Home first, End last, Escape closes.
  - `MainWindowViewModel` gains `Viewer` (a `ViewerViewModel`), like `Search` and `Upload`.
- **The web page** (`src/Scrinium.Desktop/Viewer/viewer.html` plus a small `viewer.js`; shipped next to the app, copied to the output):
  - **Drawing:** one `<canvas>`. A page is drawn to fit the width and redrawn on resize. Nothing else: no pdf.js viewer UI, no toolbar, no text layer.
  - **C# side:** `PdfPageScript` (pure, in `Scrinium.Desktop/Viewer`) builds the `InvokeScript` calls:
    - `showPage(base64)`, `showMessage(text)`, `clear()`
    - built with `JsonSerializer` for the arguments, never by gluing strings together.
  - **Untrusted PDFs:**
    - pdf.js runs with `isEvalSupported: false`
    - the page has a strict Content-Security-Policy (no network origins)
    - navigation away from the viewer page is cancelled (`NavigationStarted`)
    - new windows are refused (`NewWindowRequested`)
    - dev tools are off in Release
- **pdf.js itself:**
  - **Source:** the latest stable `pdfjs-dist` release from `github.com/mozilla/pdf.js/releases`, Apache 2.0.
  - **Files:** only `build/pdf.min.mjs` and `build/pdf.worker.min.mjs`, about 1.5 MB together. They are checked in under `src/Scrinium.Desktop/Viewer/pdfjs/` with its `LICENSE` and a `VERSION` file naming the release and the zip's SHA-256.
  - **Downloading:** the agent downloads it only after the user has approved this spec (network access). No NuGet packages are added.
- **Step 1 is a checkpoint.** Before writing the view model, prove that the bundled pdf.js and its worker load and draw a PDF in WebView2:
  - from app files
  - without a local HTTP listener
  - without turning web security off.

  Current pdf.js ships only ES modules, and Chromium blocks module scripts and workers loaded from `file://`. Try in this order:
  1. `Navigate` to `file:///…/viewer.html`. C# reads the two `.mjs` files and passes their text in through `InvokeScript`. The page turns them into `blob:` URLs, then runs `import()` and `GlobalWorkerOptions.workerPort = new Worker(blobUrl, { type: "module" })`.
  2. `NavigateToString` with the same `blob:` approach (watch WebView2's 2 MB limit on the string).

  Record the way that works in ARCHITECTURE.md (Decisions). **If neither works, stop and ask the user.** Don't fall back to a loopback listener, `--disable-web-security`, PDFium or an old UMD pdf.js on your own.

**Done when:**
- **`ScriniumApiClientTests`:**
  - `GetBundleSheetsAsync`: path and escaping, JSON mapping, 401/403/404/5xx messages, connection failure
  - `GetPagePdfAsync`: bytes on 200, "This page isn't available." on 404, a response over 50 MB refused, caller cancellation rethrown.
- **`ViewerViewModelTests`** (Moq `IScriniumApiClient`; copy `SearchViewModelTests`):
  - **Opening:**
    - opens at the given sheet, with the label and title
    - starts at the root when the sheet isn't in the bundle
  - **Navigation:**
    - Next/Previous/First/Last, and `CanGoPrevious`/`CanGoNext` at both ends
    - a one-page bundle
  - **Prefetch and cache:**
    - fetches the next 3 and previous 1, and nothing beyond
    - a cached page is not fetched again
    - the 11th page drops the least recently used
  - **Errors:**
    - a failed page shows `PageError` and still allows flipping
    - a failed sheet list
  - **Stale answers:**
    - an answer arriving after another bundle was opened is dropped
    - Close cancels outstanding fetches.
- **`PdfPageScriptTests`:** the arguments are JSON-encoded. A message containing quotes, backslashes and `</script>` produces valid script that shows the text unchanged, and the base64 round-trips.
- **`MainWindowTests`** (headless; real clicks and keys):
  - double-clicking a result opens the viewer with its title and "Page n of m"
  - the buttons and Left/Right flip and update the label
  - Escape and "Back to results" close it, and the results are still there
  - screenshot `main-window-viewer.png`.

  If `NativeWebView` can't be created on the headless platform, the page area is made by a small factory the tests replace with a placeholder. Say so in the test.
- **Live check:**
  - *Agent:* the stack is running and the app launches without errors.
  - *User, on Windows (WebView2):*
    - open a smoke-test upload from the results
    - see "Page 1 of 2" drawn, flip to page 2 and back, and see the page fit the width after resizing the window.
  - *Linux (WebKitGTK 4.1, libsoup 3):* deferred by the user. PLAN gets a new `- [ ]` follow-up for it, and UI-3 can be marked done for Windows.
- `docs/ARCHITECTURE.md`:
  - the client paragraph says how pages reach pdf.js
  - the loading decision from step 1 is recorded
  - the pdf.js version is named.
- Definition of done in AGENTS.md passes.

**Files:**
- `src/Scrinium.Client/`:
  - `IScriniumApiClient.cs`, `ScriniumApiClient.cs`
  - `Api/BundleSheets.cs`, `Api/BundleSheet.cs` (new)
  - `ViewModels/ViewerViewModel.cs` (new), `ViewModels/MainWindowViewModel.cs`
  - `ClientServiceCollectionExtensions.cs`
- `src/Scrinium.Desktop/`:
  - `Views/MainWindow.axaml(.cs)`
  - `Viewer/` (new): `viewer.html`, `viewer.js`, `pdfjs/` (with `LICENSE`, `VERSION`), `PdfPageScript.cs`, a `PdfPageView` control hosting `NativeWebView`
  - `Scrinium.Desktop.csproj` (copy `Viewer/**` to the output)
- Tests:
  - `tests/Scrinium.Client.Tests/ScriniumApiClientTests.cs`, `ViewerViewModelTests.cs` (new), `MainWindowViewModelTests.cs`
  - `tests/Scrinium.Desktop.Tests/MainWindowTests.cs`, `Viewer/PdfPageScriptTests.cs` (new)
- `docs/ARCHITECTURE.md`, `PLAN.md`.

**Out of scope:**
- Thumbnails and bundle browsing (UI-1).
- Zoom, rotation, text selection or search inside a page, printing and downloading.
- Whole-bundle PDF and original download (ASM-2).
- Re-rendering missing pages (RENDER-1).
- Refresh tokens (UI-6).
- WASM.
- Any server change.
- New NuGet packages.

**Notes from implementing (2026-12-17):**
- **pdf.js 6.5.438 ships no `.min.mjs`.** `build/pdf.mjs` (870 KB) and `build/pdf.worker.mjs` (2.2 MB) are checked in instead, unchanged.
- **Step 1:** approach 1 works, with one change. Neither a module worker nor a classic worker starts from the `file://` page (classic fails on `import.meta`), so the worker module is imported on the page and pdf.js runs it on that thread (`globalThis.pdfjsWorker`). Recorded in ARCHITECTURE.md.
- **Headless tests:** `NativeWebView` constructs, but WebView2 fails inside (`RPC_E_CHANGED_MODE`). So `PdfPageView.WebViewFactory` exists, and the tests return `null` (a placeholder is shown).
- **Optional pdf.js assets** (wasm decoders, standard fonts, cmaps) are not loaded: follow-up VIEW-1.