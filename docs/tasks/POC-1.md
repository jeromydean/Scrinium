# POC-1: Viewer (Dock.Avalonia, document tabs, side by side, inspector)

**PLAN item:** Roadmap §0, milestone POC-1: DOCK-1, SEARCH-17, SEARCH-22, UI-18, VIEW-2, UI-19, UI-14 (one spec for the milestone). **Status:** reviewed 2026-12-22: the user accepted every recommendation in **Open for review**. Changed since: 10 open documents may take up to 2.5 GB (measured 2.2 GB in slice 1, about 180 MB a page); on Linux the `docking-webview` check runs its steps through Dock's factory instead of printing SKIP, because drags don't dock under WSLg. **VIEW-2 folded into slice 3** by the user, 2026-12-22, after its spike (**Spike results (VIEW-2)**, `docs/benchmarks/VIEW-2.md`); its part of slice 3 (point 7) was reviewed the same day: the user accepted the recommendations in questions 9 to 12. **Slice 4 revised before code** (2026-12-22) against slices 1 to 3; reviewed the same day: the user accepted the recommendations in questions 13 to 16, and in question 17 (the narrow search) during the build.

**Goal:** Several documents open at once as tabs beside the search tab, in Dock.Avalonia panes that can be split side by side or moved into their own window. Each document tab has a full viewer toolbar (page box, zoom, fit, rotate, find), a page strip that marks the search's matching pages, and an inspector with the document's facts, file metadata, page text and an access summary. Search results say which pages match, and the results header shows the number of matching pages and the search time.

**How to build it:** five slices, in this order. Each one passes the Definition of done on its own and moves its items to `docs/HISTORY.md` when it's finished:

1. **Dock** (DOCK-1): the dock, the search tab, today's viewer as a document tab, the rules that keep the page alive.
2. **Matching pages** (SEARCH-17, SEARCH-22): API and OpenSearch, container tests, the 1M-sheet measurement.
3. **Document tabs** (UI-18, VIEW-2): toolbar, find, hit navigation, page strip, result rows, the preview's Hits tab, the rail's Open, and the invisible OCR text layer on scanned pages.
4. **Side by side** (UI-19): Open beside, New window, dragging tabs, linked paging.
5. **Inspector** (UI-14): endpoints, the inspector panel, the preview's Details tab.

Slices 2 and 1 don't depend on each other; 3 needs 1 and 2; 4 needs 3; 5 needs 1.

## What exists (read before writing code)

- **Target:** `design/ui-revamp/03-document-tabs-*.png` (tabs, viewer toolbar, page strip, inspector), `04-side-by-side-light.png`, `05-docking-drag-light.png`. XAML to copy: `design/Scrinium.Desktop.Concept/Views/DocTabs.axaml`, `DocViewer.axaml`, `SplitWindow.axaml`. Re-render with `.\design\render-concept.ps1`.
- **Shell:** `Views/MainWindow.axaml` docks the status bar, rail, top bar, info bar and uploads pane, then a `Panel` where `SearchView` and `ViewerView` swap on `Viewer.IsOpen`. `MainWindowViewModel` owns one `ViewerViewModel` and opens results with `OpenResultCommand` / `OpenPreviewCommand`.
- **Viewer:** `ViewerViewModel` holds one bundle: its sheets (`GetBundleSheetsAsync`), the current page's PDF (`GetPagePdfAsync`), a 10-page `PageCache`, prefetch (3 ahead, 1 behind), and thumbnails. `ViewerView.axaml` has Back, the title, first/previous/next/last, the thumbnail strip and `PdfPageView`. Zoom, fit, rotate, find, OCR text (VIEW-2), Download (ASM-2) and the details toggle are planned parts (UI-28).
- **Page drawing:** `PdfPageView` (a `Decorator`) creates one `NativeWebView` when the first page arrives, loads `Viewer/viewer.html` and sends pdf.js and the page bytes through scripts (`PdfPageScript`). **Each sheet's page is its own one-page PDF**, so pdf.js only ever sees the current page. The headless tests pass `WebViewFactory = () => null` and see `PlaceholderText`. Keys pressed inside the web page come back as `PageKeyPressed` (`ViewerKeys`).
- **Search:** `OpenSearchSearchService` collapses on `bundle_id` (one hit per bundle, the best sheet), counts bundles with a `cardinality` aggregation and sets `track_total_hits: false`. The index has `sheet_id`, `position` (sparse, see `Sheet.Position`), `bundle_id`, `doc_number` and the rest of `OpenSearchFields`; **no page number**. `SearchFilters.DocumentNumbers` already filters by document number.
- **Data behind the inspector:** `Bundle` (number, created at and by, ACL tokens), `Sheet` (uploaded at and by, page text and its `PageTextSource`), `SourceFile` (file name, content type, size, page count, `ConvertedFromId`), `SourceFileMetadata` (normalized key/value pairs, stored on the original for conversions; well-known keys in `FileMetadataKeys`). ACL rows have no permission level yet (SEC-1 is POC-3). Tokens are `user_<sub>`, `role_<name>`, `dept_<name>` (`AccessTokens`). Uploaders are stored as subjects, not names.
- **API:** `GET /api/bundles/{id}/sheets` (sheet ids and dense page numbers), `GET /api/sheets/{id}/renditions/{kind}`, `GET /api/search`. A bundle the caller can't see answers 404.
- **Planned parts this milestone enables** (`PlannedFeatures`): `OpenDocuments` (rail, UI-18), `ZoomOut`, `ZoomIn`, `FitWidth`, `Rotate`, `FindInDocument` (UI-18), `OpenBeside`, `NewWindow` (UI-19), `HitsTab` (SEARCH-17), `MatchingPages` (SEARCH-22), `DetailsTab`, `DetailsPanel` (UI-14). Each slice removes its entries and enables the controls. `docker/ui-live-check.ps1` fails while an entry names an item that is no longer open in PLAN.md.
- **Tests and checks:** `MainWindowTests` (+ `.SearchScreen`, `.Planned`), `ViewerViewModelTests`, `PreviewViewModelTests`, `SearchViewModelTests`; live checks `SearchAndOpenCheck`, `ThumbnailStripCheck`, `SearchScreenCheck`, `PlannedCheck`, `LookCheck`. The live check runs `MainWindow` **headless**, so it can't see the WebView2 page.

## Decisions already made (don't revisit)

- Dock.Avalonia for tabs, split panes and floating windows (user, 2026-12-22; `docs/ARCHITECTURE.md` "Decided changes (UI revamp)"). Approved for `Scrinium.Desktop` only, pinned, notice in `third-party/`.
- Access details only for Manage; everyone else sees a summary (UI-14's open question, settled 2026-12-22).
- Planned parts are shown disabled with a "coming soon" tooltip and need an open PLAN item; no fake data (UI-28).
- Window and pane layout stay on the machine; saved layouts come later (PREF-1 and UI-19's "later").
- Scrinium stays general-purpose: no industry wording.
- The page viewer stays pdf.js in `NativeWebView`, one page PDF per sheet. Whole-bundle PDFs are ASM-2, not this milestone.

## Spike results (DOCK-1, run 2026-12-22 on Windows 11 and in WSL Ubuntu, throwaway project outside the repo)

The spike opened three documents, each a `NativeWebView` page with a random load id and a counter ticking every 100 ms. It then switched tabs, split, floated, docked back and closed through Dock's factory, and dragged tabs out of the window, back in and to a pane's edge with real mouse input. After each step it read each page's load id and counter through `InvokeScript` and took a screenshot.

**Packages.** Dock.Avalonia **12.2.0** (MIT, https://github.com/wieslawsoltes/Dock) needs Avalonia ≥ 12.2.0, which fits the app's 12.2.2. Use `Dock.Avalonia`, `Dock.Avalonia.Themes.Fluent` and `Dock.Model.Mvvm`, all 12.2.0. `Dock.Model.Mvvm` builds on CommunityToolkit.Mvvm ≥ 8.4.0 (the client already uses 8.4.2). They bring in `Dock.Model`, `Dock.Settings`, `Dock.MarkupExtension`, `Dock.Controls.ProportionalStackPanel`, `Dock.Controls.Recycling` and `Dock.Controls.DeferredContentControl` (same version, same author, MIT).

**What breaks without care.** By default a document's view is built again on every tab switch, split or move, and the `NativeWebView` inside it reloads: a new load id each time. `NativeWebView`'s own docs say why: *"Without BeginReparenting executed, native control will always be destroyed, when it's detached from parent before attaching to a new one."* Setting Dock's `ControlRecycling` as an attached property on the `DockControl` didn't change that. Three more problems showed up:
- A data template registered on the main `DockControl` doesn't reach floating windows, which opened empty.
- Dock's drag preview builds the dragged document's content through the same template, so it would take the live web view, then rebuild the template with `null` when the drag ends (crash).
- Handing one cached view straight to the template left the visible pane blank when Dock built a document's content twice (`DeferredContentControl`).

**What works** (every step kept the same load id and a counter that never stopped, the screenshots showed every page where it belonged, and no reloads happened):
1. **One web view per open document**, created once and owned by the document, never by a template.
2. **The template returns a new, light host each time** (a `Decorator`). The host that is attached to the visual tree claims the document's view (taking it from the previous host); a detached host lets it go.
3. **A reparenting scope is always open:** after the first page load the view opens `NativeWebView.BeginReparentingAsync()`. Each time the web view is attached again, the old scope is disposed (which moves the native control to its new parent) and a new one is opened. Closing the document (`Factory.OnDockableClosed`, which fires) disposes the scope while the view is detached, which frees the native web view.
4. **`DockSettings.ShowDockablePreviewOnDrag = false`**: the drag preview shows the tab title, never content.
5. **The data template is registered at app level** (`Application.DataTemplates`), so floating windows find it.

Results with these rules:
- Tab switches: the hidden pages keep running.
- `SplitToDock` right.
- `FloatDockable` of a loaded page into a new OS window (the hardest case: a new native parent).
- Moving it back from that window.
- Real drags: tab out of the window (floats), back onto the pane's centre (docks as a tab), onto the pane's right edge (splits).
- Close.

Two notes on test method: moving between windows through `Factory.MoveDockable` by hand once left a duplicate tab (real drags didn't), and one automated drag missed its target (a timing problem in the test; the rerun passed).

**Headless.** Under `Avalonia.Headless` a real click on a tab activates it, and a headless mouse drag of a tab to the right edge splits the pane, so `MainWindowTests` can drive the dock with real input.

**Linux (WebKitGTK), run 2026-12-22 in WSL Ubuntu 24.04 with WSLg (X11 through XWayland).** Setup, approved by the user: `libwebkit2gtk-4.1-0` (the web view loads `libwebkit2gtk-4.1.so.0` and GTK 3), `libice6`, `libsm6` (Avalonia's X11 backend fails to start without `libICE.so.6`), `libfontconfig1`, `libicu74`, `fonts-dejavu-core`, and the .NET 10.0.405 SDK in `~/.dotnet`.
- **The page survives, same as Windows.** With the five rules every programmatic step passes: tab switches, `SplitToDock`, floating a loaded page into a new window, moving it back, closing (which frees the web view). Load ids and counters never changed, and window captures (`XGetImage` per window) show each page drawn where it belongs. Without the rules, Linux reloads exactly like Windows.
- **Drag and drop docking did not work on WSLg.** Mouse input came through XTest. A press on a tab starts Dock's drag (`IsDraggingDock` true) and the release reaches the `DockControl` at the drop point, but the drop never splits or docks.
  - With floating guides (`UseFloatingDockAdorner`) the tab floats instead.
  - With in-window guides, or with `UseManagedWindows`, nothing happens.
  - The main window is deactivated during every drag: WSLg's compositor gives focus to Dock's drag-preview window, which Windows doesn't do.
  - The page survived all of it.
  - Whether this is WSLg (Weston, rootless XWayland, releases outside the window going to the Windows desktop) or Dock on X11 in general can't be told on this machine: **it needs a real Linux desktop** (a VM or hardware, X11 and Wayland sessions). *(2026-12-22: it was WSLg. Drags dock on a real Fedora desktop, GNOME on Wayland; see Open for review 2.)*
- Commands that move tabs through the factory (Open beside, New window, the tab menu's Move to new window) work on Linux, so side by side and floating don't depend on drag and drop there.

**Cost to keep in mind.** A hidden tab keeps its web view (one WebView2 or WebKitGTK instance per open document). Slice 1 measures the memory with 10 open documents.

## Spike results (VIEW-2, run 2026-12-22, throwaway harness and Tika container outside the repo)

Details and tables in `docs/benchmarks/VIEW-2.md`. In short:
- **Tika returns hOCR through a preset:** `"outputType": "HOCR"` in the `tesseract-ocr-parser` settings. It gives the same words as today's text answer (identical sequences on three pages), in no measurable extra time, with word boxes, line baselines, `x_size`, `textangle` and confidences. One request per page still does it all.
- **Coordinates:** Tika renders the displayed page (`/Rotate` applied, cropped to the crop box). Scale is the displayed width in points over the hOCR page width in pixels; then a rotation by `/Rotate` around the crop box corner that is displayed bottom-left. Checked with a debug overlay on plain, `/Rotate 90`, offset crop box and sideways pages.
- **pdf.js:** invisible words (`3 Tr`) in Tesseract's 572-byte glyphless font, stretched with `Tz` to each word box. Median coverage 0.96–0.99 of each word box. Selecting the whole layer gives exactly the OCR text, and every OCR line and phrase is found in pdf.js's text content. Tesseract's own PDF output did worse (36 of 47 lines found on a form) and needs its CLI next to the worker.
- **Size:** about 4 KB per page plus about 14 bytes per word (1.5 % of a 300 DPI scan page). The word boxes as gzipped JSON: 3–6 KB per dense page.
- **Settled:** the Ocr stage rewrites the page PDF after OCR (before Attach, so no sheet is ever visible without its layer). The word boxes are kept as a blob per page, because page PDFs are a cache and a re-rendered page would lose a layer that lived only inside it. Every path that writes the page PDF of a page with words applies the layer.
- **Found on the way:** empty form fields come back as junk words (`|`, `)`) that stretch spans across the field; they need a filter. `/Rotate` pages need pdf.js's rotation CSS for the text layer, the same rules the viewer's rotate needs.

## Slice 1: Dock (DOCK-1)

**Changes:**

1. **Packages and notices.** Add `Dock.Avalonia`, `Dock.Avalonia.Themes.Fluent` and `Dock.Model.Mvvm` 12.2.0 (pinned) to `Scrinium.Desktop` only. Add `third-party/licenses/dock.txt` (MIT text and copyright from the packages) and a row in `third-party/README.md`. Extend `ThirdPartyLicensesTests` if it lists packages.

2. **Client model, Avalonia-free** (`Scrinium.Client/ViewModels/`):
   - `DocumentViewModel`: today's `ViewerViewModel` renamed and made per document (one bundle, its own cache, prefetch and thumbnails, `Title`, `BundleId`). Its `CloseCommand` is replaced by the workspace's close.
   - `DocumentWorkspaceViewModel`: the open documents (`ObservableCollection<DocumentViewModel>`), `ActiveDocument`, `IsSearchActive`, `OpenAsync(bundleId, sheetId)` (activates an already open tab of the same bundle and goes to that sheet, else adds one), `Close(document)` (cancels its loads), `ActivateSearch()`, `ActivateNext/Previous()`. It holds no Dock types.
   - `MainWindowViewModel` gets `Documents` in place of `Viewer`. `OpenResultCommand` and `OpenPreviewCommand` open a tab and activate it. Sign-out and session end close every document.

3. **Desktop dock** (`Scrinium.Desktop/Docking/`):
   - `ScriniumDockFactory : Dock.Model.Mvvm.Factory`. Layout: root → horizontal `ProportionalDock` → one `DocumentDock`. The first dockable is the **search document** (`CanClose = false`, `CanFloat = false`, `CanDrag = false`, title from the query and total, e.g. `"harbor street" · 1,284`, or "Search" while empty), then one `DocumentTab : Document` per `DocumentViewModel`.
   - `DockWorkspaceSync` mirrors `DocumentWorkspaceViewModel` into the factory (added, removed, activated) and back (a tab closed or activated by Dock updates the view model), so the client stays the source of truth and stays testable without Avalonia.
   - The web view rules from the spike: `DocumentPageHost : Decorator` (the template's light host, claims the view on attach); `DocumentTabView` (the document's view: toolbar, thumbnail strip, `PdfPageView`), created once per document. `PdfPageView` gets a `KeepAlive` mode: it opens and renews the reparenting scope as described, and `Release()` disposes it. The factory's `OnDockableClosed` calls it. App-level data templates for the search document and `DocumentTab`. `DockSettings.ShowDockablePreviewOnDrag = false`.
   - `MainWindow.axaml`: the `Panel` with `SearchView`/`ViewerView` becomes a `DockControl`. The rail, top bar, status bar, info bar and uploads pane stay outside the dock.
   - Dock's Fluent theme goes in `App.axaml`, restyled to the app's theme (`Styles/Theme.axaml` brushes) so the tabs look like the concept's: icon, "10423 · Lease agreement" title, close ×, accent underline on the active tab.

4. **Behavior kept or changed:**
   - Double-click or Enter on a result, or Open in the preview, opens a tab and activates it. "Back to results" goes away: Escape in a document (also inside the web page, through `PageKeyPressed`) activates the search tab and leaves the document open.
   - Ctrl+W closes the active document; Ctrl+Tab and Ctrl+Shift+Tab move between tabs (the search tab included).
   - Page keys (Left/Right, PageUp/PageDown, Home/End) work in the active document as today.
   - **Tab titles:** "Document 10423" (`DocumentTitle.For`) until slice 5 gives the bundle's display title.

5. **Real-window docking check** (the live check is headless and can't see a web view). A new Windows-only check `docking-webview` in `Scrinium.Desktop.LiveCheck` runs with `--real-window`, which starts the real desktop platform instead of the headless one. Steps:
   - Upload two fresh documents and open both.
   - Read each page's load token: `viewer.js` sets `window.scriniumLoadId` once; a `PdfPageView.GetLoadIdAsync()` diagnostic reads it.
   - Then, with real mouse input (Win32 `SetCursorPos`/`mouse_event`, as in the spike): switch tabs, drag a tab to the pane's right edge (split), drag it out of the window (floats), drag it back onto the pane's centre, close one.
   - After each step it checks the load ids haven't changed, `PdfPageView.LoadCount` is still 1, and the visible pane's page isn't blank. It saves a screen capture of each step.
   - It prints `SKIP` on other platforms.
   - The helpers that pick the drag points are pure and tested in `tests/Scrinium.Desktop.LiveCheck.Tests/`.

**Done when:**
- The search screen is the first tab of the dock; opening results adds document tabs; nothing else in the shell moved.
- `Scrinium.Client.Tests` (`DocumentWorkspaceViewModelTests`, `DocumentViewModelTests` from today's `ViewerViewModelTests`):
  - open adds and activates a tab; opening the same bundle again activates it and goes to the sheet;
  - close cancels the document's loads and activates a neighbour; closing the last one activates search;
  - next/previous wrap and include search;
  - sign-out closes all;
  - each document keeps its own page and cache.
- `MainWindowTests` (real clicks and keys):
  - double-click and Enter open a tab, Open in the preview opens a tab;
  - a click on a tab activates it; × and Ctrl+W close it; Ctrl+Tab moves on;
  - Escape goes back to search with the document still open;
  - page keys in the active document;
  - a headless drag of a tab to the right edge splits the pane;
  - the search tab can't be closed or dragged;
  - screenshots, light and dark, with three tabs open.
- `docking-webview` passes on Windows, and the agent looks at its screen captures. Its log gives the app's working set with 1 and with 10 open documents; record both in HISTORY. If 10 documents take more than 1.5 GB, stop and ask the user about a limit.
- **Linux** (split out by the user on 2026-12-22 as DOCK-2 and deferred until after the POC): the agent runs the app in WSL (set up during the spike; run it with `~/.dotnet/dotnet`) and checks that a document's page survives a tab switch, a split (through the factory), floating and docking back. The user checks dragging tabs on a real Linux desktop (see **Open for review** 2). If the page reloads or breaks, stop and ask the user.
- The rest of the live check passes (`SearchAndOpenCheck`, `ThumbnailStripCheck` updated for tabs).
- Definition of done passes (no container tests: nothing in persistence, the outbox, OpenSearch or storage changes).

## Slice 2: Matching pages and search time (SEARCH-17, SEARCH-22)

**Changes:**

1. **Matching pages per hit (SEARCH-17).** `collapse` gets `inner_hits` named `pages`: `size` = the request's page limit, `_source` = `sheet_id`, `position`, sorted by `position asc`. Each inner hit's `hits.total` is the bundle's number of matching sheets.
   - **Page numbers come from PostgreSQL**, because positions are sparse and only the database knows the current order. For one search page (≤ 50 bundles) one query numbers the sheets of those bundles by position (`row_number() over (partition by "BundleId" order by "Position")`), restricted to the caller's tokens, and keeps the matched sheet ids. A matched sheet that has left the bundle since it was indexed is dropped. New method on a reader interface (e.g. `IBundleReader.GetPageNumbersAsync(bundleIds, sheetIds, tokens, ct)`).
   - `GET /api/search?pages=N`: how many matching pages to return per hit, 0 to 1000, default 20; anything else is 400 (in `SearchRequestParser`). The viewer asks for one document with a high limit (slice 3).
   - `SheetSearchHit` / `SearchHitResponse` / client `SearchHit` get `MatchingPages` (a list of `{ sheetId, pageNumber }`, in page order, at most `pages`) and `MatchingPageCount` (all matching sheets of the bundle, even above the cap). A blank query (everything matches) returns no page list and a count equal to the bundle's indexed sheets. Update the OpenAPI text.

2. **Matching pages and search time (SEARCH-22).** The search answer gets `MatchingPageTotal` (sheets, not bundles), `MatchingPageTotalIsLowerBound` and `TookMs` (OpenSearch's `took`).
   - The count comes from `track_total_hits`, which counts sheets; the collapse doesn't change it.
   - Measure first (point 3). If an exact count adds more than 50 ms at p95 at 1M sheets, set `track_total_hits` to 10,000 and return `MatchingPageTotalIsLowerBound = true` above it; the client shows "more than 10,000 matching pages".

3. **Measure** with `.\docker\search-benchmark.ps1 -Sheets 1000000` (add the scenarios to `src/Scrinium.SearchBenchmark`): today's request; with `inner_hits` at `pages=20`; and with `track_total_hits: true`, for a common word, a rare word and a blank query, at the usual token mixes. Write the numbers into `docs/benchmarks/search-benchmark.md`. If `inner_hits` adds more than 100 ms at p95, stop and ask the user (options: fewer pages per hit, or a second request only for the hits on screen).

**Done when:**
- `OpenSearchSearchServiceTests`: the request body has `inner_hits` with `size` from `pages`, and none at `pages=0`; `track_total_hits` as decided; parsing of inner hits, totals and `took`.
- `SearchRequestParserTests`: `pages` default, 0, 1000, 1001 and -1 give 400, not a number gives 400.
- Endpoint test: the new fields in the JSON; page numbers mapped from positions; a stale sheet dropped.
- Container tests (`OpenSearchSearchTests`): a bundle with matches on pages 2 and 5 of 6 returns those sheets and count 2; the cap; the count above the cap; `MatchingPageTotal` counts sheets across bundles; ACL still filters inner hits. A `PostgreSQL` container test for the page-number query: sparse positions, a moved sheet, tokens.
- The benchmark report has the three scenarios at 1M sheets, and the decision on `track_total_hits` is written in HISTORY.
- Definition of done passes, including `.\docker\container-tests.ps1`.

## Slice 3: Document tabs (UI-18)

**Changes:**

1. **Viewer toolbar** (concept `DocViewer.axaml`, replaces today's top row of `ViewerView`), left to right:
   - Page strip toggle.
   - Previous, a **page box** (type a number, Enter goes there; out of range shakes back to the current page) "/ 12", next. First/last stay on Home/End.
   - Zoom out, zoom level (a box with 50 %, 75 %, 100 %, 125 %, 150 %, 200 %, Fit width, Fit page), zoom in.
   - Rotate (a quarter turn clockwise).
   - Find in document (point 2) with "2 of 6" and up/down.
   - Show OCR text (point 7). Download (ASM-2) stays planned; the details toggle stays planned until slice 5.
   - Zoom, fit and rotation live in `DocumentViewModel` and are sent with each page (`PdfPageScript.ShowPage(pdf, scale, rotation)`, or a separate `SetView` call), so flipping pages keeps them. Rotation only changes the view, never the stored page.
   - Ctrl+plus, Ctrl+minus and Ctrl+0 zoom; Ctrl+wheel over the page zooms. `viewer.js` scrolls a page larger than the pane.

2. **Find in the document.**
   - **Which pages:** the search API with this document's number as the filter and `pages=1000` (slice 2). The answer is the list of matching pages.
   - **Navigation:** "2 of 6" counts matching pages; Enter, the down arrow and F3 go to the next matching page, Shift+Enter, the up arrow and Shift+F3 to the previous one, wrapping around.
   - **Marks on the page:** `viewer.js` marks the query's words on the shown page with pdf.js's text layer (case- and accent-insensitive, words and quoted phrases; operators and `*` ignored for marking). Scanned pages have a text layer once point 7 is in. A page still without one (OCR read nothing, or a page OCR'd before the dev stack was reset) shows no marks but still counts as a matching page. The find bar then says "match on this page, no text layer to mark".
   - **Entry points:** Ctrl+F focuses the box. A document opened from a search starts with the box filled with that search's query and on the page that was clicked.
   - Find is a server search, so it uses the user's access, and the same words match as in the search (stemming and accent folding).

3. **Page strip:**
   - The thumbnail strip gets a toggle (closed state kept per tab) and the concept's look.
   - Matching pages get the accent dot with a number. The number is the page's position in the find order (1, 2, 3 …), not a count of hits on the page: SEARCH-17 gives matching pages, not hits per page (see **Open for review**).
   - The strip loads thumbnails only for items on screen, reusing UI-10's `ResultThumbnailLoader`.

4. **Search screen:**
   - Result rows get "Matches on pages 3, 7, 9 and 4 more" from `MatchingPages` / `MatchingPageCount` (nothing with a blank query). A click on a page number opens the document at that page.
   - The results header shows "3,912 matching pages · 0.21 s", or "more than 10,000 matching pages · 0.21 s", replacing the SEARCH-22 tag.
   - The preview's **Hits** tab lists the bundle's matching pages (thumbnail and "Page 7"); a click shows that page in the preview.

5. **Rail:** **Open** is enabled while a document is open, with the number of open documents as a badge; clicking it activates the last active document. **Search** activates the search tab.

6. Remove `ZoomOut`, `ZoomIn`, `FitWidth`, `Rotate`, `FindInDocument`, `OpenDocuments`, `HitsTab`, `MatchingPages` and `OcrTextLayer` from `PlannedFeatures` and enable their controls.

7. **OCR text layer (VIEW-2).** It doesn't depend on points 1 to 6. Build it first, so find's marks (point 2) can be checked on scans.
   - **Tika:** the `ocr` preset in `docker/tika/tika-config.json` gets `"outputType": "HOCR"` (`TikaFixture` mounts the same file). Nothing else in the config changes.
   - **Reading:** `IPageOcr.RecognizeAsync` returns an `OcrPage?` (new records in `Scrinium.Core/Ingestion`): the text; the hOCR page width and height in pixels; and lines, each with its box, baseline slope and offset, `x_size`, `textangle` and words, each word with its text, box and confidence. A new pure `HocrReader` (`Infrastructure/Extraction/Tika`) reads the answer. The text is the words joined by spaces and the lines by newlines, tidied as `TikaPageTextReader` does. A page with no words gives `""`. `TikaOcr`'s answer table is unchanged; hOCR that can't be read is an `ExtractionFailedException`.
   - **Word boxes are kept:** one blob per page (source file, page) under its own key (`OcrWordsKeys.For`, suffix `ocrwords`), never a `RenditionKind`, so the rendition endpoint never serves it and no cache rule touches it. Compact JSON, gzipped, through `IStorageService`. Written only for pages whose stored text has source `Ocr`.
   - **Writing the layer:** `OcrTextLayer.Apply(pagePdf, page)`, pure, PDFsharp, in `Scrinium.Ingestion/Rendering`. It does the spike's mapping (`/Rotate` 0, 90, 180, 270, crop box, `textangle`), uses the glyphless font (an embedded resource), puts invisible text in one appended content stream after the page's own content wrapped in `q`/`Q`, and touches nothing else on the page. It leaves out words with no letter or digit and a confidence under 50 (they stay in the page text), and starts a new run instead of stretching a space across a gap wider than 1.5 line heights.
   - **Ocr stage:** for a page whose OCR text wins (`OcrPagePlanner.Choose`), it stores the words blob and then the page PDF with the layer (same rendition key) before the batch's commit. Both writes are idempotent, so a retried batch writes them again. A page whose text layer wins, or that OCR couldn't read, gets neither.
   - **Rendered again:** `RenditionRequestProcessor`, and the Ocr stage's own re-render of a missing page PDF, apply the layer when the page's words blob exists. One shared helper does it, so no path writes a scanned page PDF without its layer. Thumbnails and previews don't change.
   - **Viewer:** `viewer.js` renders pdf.js's `TextLayer` over the page (point 2 needs it too), with the text layer rules from the same release's `web/pdf_viewer.css`, including the `data-main-rotation` rules, noted in `pdfjs/VERSION`. Selecting with the mouse, Ctrl+A and Ctrl+C work in the page (`ViewerKeys` must let them through).
   - **Show OCR text** (the planned toggle, `OcrTextLayer`): enabled when the shown page's text comes from OCR. `viewer.js` sees the glyphless font in the page's text content, so no API change is needed. When on, the recognized words are tinted, so the user sees what OCR read and where. Selection works with it on or off. Kept per tab.
   - **Dev stack:** pages OCR'd before this have no words blob and no layer. Reset with `.\docker\down.ps1 -Volumes` and `.\docker\up.ps1` (the slice already needs it for `pages=1000`); no backfill.

**Done when:**
- `Scrinium.Client.Tests`:
  - page box (valid, out of range, not a number);
  - zoom steps, limits and presets; rotation cycles; zoom and rotation kept across pages;
  - find: asks with the document's number and `pages=1000`; "2 of 6"; next and previous wrap; nothing found; prefilled from the search; a stale answer dropped when the query changes;
  - strip markers in find order;
  - row text for 0, 3 and 7-of-10 matching pages;
  - header text (exact, lower bound, 0 s rounding).
- `viewer.js` changes are covered by `PdfPageScript` tests (scripts built with `JsonSerializer`, never string concatenation) and by the real-window check (point below).
- VIEW-2:
  - `Scrinium.Infrastructure.Tests`: `HocrReader` (words, lines, baseline, `textangle`, a page with no words, malformed hOCR); `TikaOcr` with an hOCR answer (`RecordingHttpMessageHandler`); the words JSON round trip.
  - `Scrinium.Ingestion.Tests`: `OcrTextLayer` puts each word's text matrix where the mapping says for `/Rotate` 0, 90, 180 and 270 and an offset crop box (read back from the content stream). It drops junk words and breaks runs at wide gaps, and the page renders pixel-identical through PDFium before and after. The size stays under 5 KB + 20 bytes per word.
  - The Ocr stage (`DocumentIngestionIntegrationTests` style): an OCR'd page gets its words blob and a page PDF with the layer; a page whose text layer wins gets neither; a retried batch writes them again. `RenditionRequestProcessor` applies the layer to a page rendered again when words exist, and not when they don't.
  - `Scrinium.Containers.Tests`: the real Tika's `ocr` preset answers hOCR, and `TikaOcr` reads the same text as before on the existing OCR test pages; the words blob round-trips through SeaweedFS.
  - `MainWindowTests`: the Show OCR text toggle is enabled only on an OCR page and is kept per tab.
- `MainWindowTests`:
  - toolbar buttons and keys change the view model;
  - Ctrl+F focuses find; F3 and Shift+F3 move between matching pages;
  - a click on a strip item; strip toggle;
  - "Matches on pages …" in a row; a click on a page number opens that page;
  - the results header text; the Hits tab;
  - the rail's Open badge and click;
  - screenshots, light and dark, of a document tab with find active.
- Live check: a new `-Only document-tabs` check uploads a document whose text matches on known pages, searches, sees "Matches on pages …" and the header text, opens it, checks find's "1 of n" and F3, and saves `document-tabs-light`/`-dark`. `docking-webview` (slice 1) gains a step that zooms, rotates and finds, and checks the page didn't reload. It also opens a scanned page (an upload through `SampleScanner`) and reads, through `InvokeScript`, that its text content holds a known phrase, find marks it, and the layer sits on the page after a rotate. The agent compares the screenshots with `03-document-tabs-*.png`.
- Definition of done passes.

**Deviations (as built, 2026-12-22):**
- Find asks through its own client call, `IScriniumApiClient.FindInDocumentAsync(query, documentNumber)` (`limit=1`, `pages=1000`), not through `SearchAsync`.
- When the shown page isn't a matching page, find reads "– of 6" (an addition to "2 of 6" and "No matches").
- The words JSON round trip is tested in `Scrinium.Core.Tests` (`OcrWordsJsonTests`), where `OcrWordsJson` lives, not in `Scrinium.Infrastructure.Tests`.
- The toolbar has no First/Last buttons (Home/End only, as point 1 says). A strip item shows its page number (and the find dot), with "Page 7" as its accessible name.
- The page box shakes by animating its margins (an animation can't target a `TranslateTransform` directly).
- The real-window steps are their own check, `viewer-webview` (`.\docker\ui-live-check.ps1 -RealWindow -Only viewer-webview`), not a step inside `docking-webview`. The scan is `SyntheticScan`'s PNG, as in `ocr-search`. The check reads `diagnostics()` from `viewer.js` through `PdfPageView.GetDiagnosticsAsync` (`ViewerDiagnostics`). There, `rotation` is the rotation as last drawn and `busy` says a draw is running, so the check waits for the screen, not only for the requested view.
- `document-tabs` opens the document from the row's page 3 link, so find starts at "2 of 2". Enter in the find box wraps to page 1 ("1 of 2"), and F3 goes back to page 3.
- The text layer rules in `viewer.html` were written by hand after `web/pdf_viewer.css` and checked in the spike, not copied from the release zip (no network access); `pdfjs/VERSION` says so.

## Slice 4: Side by side (UI-19)

**Revised 2026-12-22 before code** against what slices 1 to 3 built; review questions 13 to 16. The layout differs from the concept in one way that drives the rest: the concept has one tab row above the panes, but in Dock **each pane has its own tab strip**, and the search tab lives in the main pane (the one with id `Documents`, which never collapses). So "side by side" means the main pane on the left (search and documents) and a **beside pane** on the right, and the search screen can stay visible next to a document.

**Changes:**

1. **Which documents are shown (client).** `DockWorkspaceSync` tells each `DocumentViewModel` whether it is the selected tab of some pane, in the main window or a floating one: `IsShown`. The workspace counts them (`ShownDocumentCount`). The client still holds no Dock types. Linked paging (point 5) works from `IsShown` alone.

2. **Open beside** (preview button; Ctrl+Enter or a middle click on a result row):
   - The document opens as a tab in the **beside pane**, the main window's document dock right of the main pane. The first Open beside creates that pane (`SplitToDock(Documents, …, Right)`, half the width); later ones add tabs to it. When the user has closed or merged it, the next Open beside creates it again.
   - The main pane is not changed (question 13): opened from the search screen, the results stay on the left and the document shows on the right.
   - **A document that is already open** keeps its tab and its web view: its tab moves to the beside pane (`MoveDockable`; no reload, the slice 1 rules), unless it is already there, in which case it is only activated.
   - The workspace gets `OpenAsync(bundleId, sheetId, findQuery, placement)` with `DocumentPlacement` `Active` (today's behaviour: the active tab's pane in the main window, else the main pane), `Beside` or `NewWindow`. The sync turns the placement into Dock calls.

3. **New window** (preview button): the document opens floating (`FloatDockable`), in a window of about 900 × 700 on top of the main window. An already open document's tab floats (same web view).
   - A floating window gets the app's icon, the title "<tab title> · Scrinium", the app theme, and the same keys as the main window (question 15): Ctrl+W, Ctrl+F4, Ctrl+Tab and Ctrl+Shift+Tab, Ctrl+F, F3 and the page keys. Ctrl+K brings the main window forward with the search box focused.
   - Opening another document with plain Open while a floating document is active puts it in the main window, as today.
   - Closing the main window closes the floating ones (`DockSettings.CloseFloatingWindowsOnMainWindowClose`) and frees their web views.

4. **Tab menu.** Each document tab's context menu (`DocumentTabStripItem.DocumentContextMenu`, replacing Dock's) has:
   - **Move beside**, or **Move to the main pane** when the tab is already in the beside pane;
   - **Move to new window**, or **Move to main window** in a floating window;
   - **Close** and **Close others** (Close others closes every other document; the search tab stays).

   The search tab has no menu. Each entry goes through the workspace, like the buttons.

5. **Linked paging** (question 14):
   - A **Link pages** toggle (chain icon) shows in a document's toolbar while two or more documents are shown. It is off by default and kept per document while the document is open.
   - When the page of a shown, linked document changes by *n* pages, every other shown, linked document moves by *n* pages too, stopping at its own first or last page. This counts every change the user makes: keys, the arrow buttons, the page box, a strip click, a find jump. Linked documents keep their page offset.
   - A move caused by the link doesn't move others in turn. A linked document hidden behind another tab doesn't move; its link takes effect again when it is shown.
   - A move made by `OpenAsync` (a result clicked for a document already open) is not passed on.
   - The pure part (who moves, to which page) lives in the client: a `LinkedPaging` class with its own tests, used by the workspace.

6. **Dragging:** tabs drag between panes, onto a pane's edges (split), out of the window (float) and back, with Dock's own guides. The guides are restyled to the concept (`05-docking-drag-light.png`): accent-bordered 36 px targets, the hot one filled, and the target area tinted with `CnDockHintBrush`. A pane emptied by a drag or a close collapses, except the main pane. The search tab stays put (slice 1).

7. Remove `OpenBeside` and `NewWindow` from `PlannedFeatures` and enable the buttons. The concept's compare bar (the shared "Side by side" toggles, "Same search hits in both", Layout buttons) is not built (question 16; layouts are out of scope).

**Done when:**
- `Scrinium.Client.Tests`:
  - `LinkedPagingTests`: two and three linked documents; one at its end; a jump by several pages; toggled off; a hidden linked document doesn't move; no chain reaction.
  - `DocumentWorkspaceViewModelTests`: placement passed through; an already open document isn't opened twice; Close others keeps the given document; closing a linked document; `ShownDocumentCount` and the Link toggle's visibility.
- `MainWindowTests` (real clicks and keys):
  - Open beside creates the beside pane and leaves the search shown in the main pane; a second Open beside adds a tab to it; Open beside of an already open document moves its tab, and its view is the same instance;
  - Ctrl+Enter and a middle click on a result open beside;
  - New window floats the tab, and Ctrl+W works in the floating window;
  - a headless drag of a tab between panes;
  - each tab menu entry; the search tab has no menu;
  - linked paging with real key presses in one pane;
  - screenshots, light and dark, of two documents side by side with the link on.
- `docking-webview` (real window) adds Open beside, Move to new window and Move to main window steps, each checked for no reload.
- A new headless live check, `-Only side-by-side`, opens two uploaded documents side by side, links them, flips pages with real keys, and checks both page boxes. It saves `side-by-side-light` and `side-by-side-dark`, which the agent compares with `04-side-by-side-light.png`.
- The user checks floating windows and drag guides on Linux by hand (DOCK-2 is deferred; the agent's own Linux run is not part of this slice). *(2026-12-22: checked on Fedora, GNOME on Wayland; all drags work and pages survive. See Open for review 2.)*
- Definition of done passes (no container tests: nothing in persistence, the outbox, OpenSearch or storage changes).

**Deviations (as built, 2026-12-22):**
- **Narrow search** (question 17, the user's choice during the build): while the main window has a beside pane, or when the search is under 640 px, the search hides the preview and its filter panel leaves the layout. The Filters button opens the panel over the results, and widening restores it as it was. A click on a result (or the arrow keys) shows it in the beside pane without taking the focus from the results (`DocumentWorkspaceViewModel.PreviewAsync`). The next result replaces that tab unless the user has used it (activated it, opened it on purpose). `HasBesidePane` is set by the sync; `MainWindowViewModel.IsSearchNarrow` suppresses the search's own preview. The 640 px threshold, not 900: the search is about 700 px wide at the window's 1100 px minimum with the uploads pane open, and must stay wide there.
- **Compact toolbar:** under 900 px a document's toolbar drops Rotate, the OCR toggle, Download, Details and the zoom buttons into a **More** menu (⋮), and the find box into a second row opened by a find button or Ctrl+F (closed by Escape in an empty box; it stays open while it holds a word). Under 440 px (a split window at its minimum width, about 350 px a pane) the zoom box and dividers go too, and More gets a Zoom submenu.
- Placements are `Active`, `Main`, `Beside` and `NewWindow` (`Main` for Move to the main pane and Move to main window). A tab changes pane by `RemoveDockable` + `AddDockable` rather than `MoveDockable`, and floats with `SplitToWindow` (900 × 700) rather than `FloatDockable`. Both keep the same view and web view (`docking-webview` steps 7 to 9).
- `SplitToDock` with a bare tab makes a pane with no tab strip, so the beside pane is a `DocumentDock` made first (`ScriniumDockFactory.CreateBesideDock`) and split in. Docks are compared by reference: a floating window's dock copies the id `Documents`.
- The tab menu is `DocumentTabMenu`, given to Dock through its resource key `DocumentTabStripItemContextMenu` in `App.axaml`. Dock gives the menu no data context, so it finds its tab through the control it is attached to. Entries come from `TabMenuEntries.For(location, documentCount)`; the sync runs them (`ITabMenu`).
- A floating window's title binds to Dock's focused tab title through a converter ("Document 50 · Scrinium"), because a set title breaks Dock's own binding.
- **Focus fix:** the main window's "focus the shown document" waits until the mouse button is released and is skipped when the focus is already inside that view. Before, it moved the focus during the press, and a button in an inactive pane (the Link toggle, an inactive tab's ×) lost the click.
- `side-by-side` reaches the search again with Escape in the document (a search from the top bar doesn't bring the search tab forward), then opens the second document with Ctrl+Enter.
- **Not built in slice 4:** the drag guide restyle of point 6. Built afterwards as UI-19a (36 px accent-bordered targets, `ScDockHintBrush` area) and UI-19b (`Docking/DockDropHighlight`: watches the opacity Dock sets on each drop area, raises a shown one to full opacity with a 2 px accent border, and marks it and its target `scHot`, which the styles fill). The real drag showed the page's native web view covering the guide, so it is drawn in Dock's own windows (`DockSettings.UseFloatingDockAdorner`), which follow their owner's theme. The `docking-webview` check captures it during the split drag in light and dark (`docking-3-drag-guide-light`/`-dark`); passed 2026-12-22.

## Slice 5: Inspector (UI-14)

**Changes:**

1. **API** (each checks the caller's tokens like `GET /api/bundles/{id}/sheets`; 404 when the bundle isn't visible):
   - `GET /api/bundles/{id}`:
     - **Facts:** document number; display title (TITLE-1's fallback: the first file's `dc:title`, else "Document <n> · <file name>"); created at; page count.
     - **Created and uploaded by:** "you" or "someone else" for the caller, never another person's subject; see **Open for review**.
     - **Files:** one per source file (original), with name, type, size, page count.
     - **Text:** counts of pages with text from the text layer, from OCR, and without text yet.
     - **Access summary:** the number of ACL entries by kind (roles, departments, people). No token values, no names.
   - `GET /api/bundles/{id}/metadata`: each original's file metadata pairs (`SourceFileMetadata`), in stored order, grouped by file.
   - `GET /api/sheets/{id}/text`: the page's text and its source (`text_layer`, `ocr`, or `pending` when not extracted yet).
   - Repository methods with SQLite tests; a container test for the queries on PostgreSQL.

2. **Inspector panel** (concept screen 03, right side of a document tab, about 380 px, resizable, toggled by the toolbar's details button; open state kept per machine for now):
   - Header: the display title and a status line ("Searchable · indexed …" is left out: there is no indexed-at time; show "Text: 10 pages text layer, 2 OCR"). The edit (pencil) and link buttons stay out: their items (TITLE-1, REC-1) come later, so they are shown disabled with their IDs.
   - Tabs: **Details**, **Text**, **Access**; **Versions** (DOC-3), **Notes** (NOTE-1) and **History** (AUDIT-2) shown disabled as planned parts.
   - **Details:**
     - **Document:** number, files (name · size), pages, uploaded (date and "by you" or "by someone else"), text source.
     - **Classification:** a `PlannedSection` for ING-2 and LATER-1. **Fields:** a `PlannedSection` for FIELD-1.
     - **File metadata:** readable names for the well-known keys (`FileMetadataKeys`: Title, Author, Subject, Keywords, Created, Modified, Creator tool, Producer …), dates in local time, the first 6 pairs, then "Show all n keys".
     - **Retention:** a `PlannedSection` for RET-1.
   - **Text:** the current page's text (follows page changes), selectable, with a Copy button and its source ("From the PDF's text layer" / "From OCR" / "Not extracted yet"); "This page has no text." when empty.
   - **Access:** the summary sentence, e.g. "Shared with 2 roles, 1 department and 1 person". Below it, a `PlannedSection` for SEC-1: "People with Manage see the groups and roles."
   - The panel's data lives in an `InspectorViewModel` per document (loaded once per document, the text per page, stale answers dropped).

3. **Preview's Details tab** shows the same Details content for the previewed bundle.

4. **Tab titles** use the display title ("10423 · Lease agreement"), with the full title as the tooltip.

5. Remove `DetailsTab` and `DetailsPanel` from `PlannedFeatures`; add entries for the new planned parts (Versions, Notes, History, edit title, link to record), each naming an open item.

**Done when:**
- API tests:
  - each endpoint's JSON;
  - 404 for a bundle without the caller's tokens;
  - "you" versus "someone else";
  - access counts by kind and no token values in the body;
  - metadata order and grouping; a conversion's metadata read from its original;
  - page text for each source and for `pending`.
- Container test for the new queries.
- `Scrinium.Client.Tests`:
  - readable key names and unknown keys kept as stored;
  - date formatting; "Show all";
  - the access sentence (singular/plural, zero);
  - the text tab follows the page; a stale page-text answer dropped.
- `MainWindowTests`:
  - the details toggle opens and closes the panel;
  - each tab's content; Copy puts the page text on the clipboard;
  - the planned tabs and sections are disabled with their tooltips;
  - the preview's Details tab;
  - screenshots, light and dark, of a document tab with the inspector open.
- Live check `-Only inspector`: an uploaded PDF with known metadata shows its title, author and page text; saves `inspector-light`/`-dark`; compared with `03-document-tabs-light.png`.
- Definition of done passes, including `.\docker\container-tests.ps1`.

**Deviations (as built, 2026-12-22):**
- The planned tabs (Versions, Notes, History) are disabled buttons in the tab row, muted like the others, not the purple planned tag; their tooltips name the item.
- The inspector's open state is shared by every open document for the session (`DocumentWorkspaceViewModel.IsInspectorOpen`), not stored between sessions (PREF-1). Its width (380 px, 280 to 720) is kept while the app runs.
- "Uploaded" is the bundle's creation time and creator (`Bundle.CreatedAt`, `CreatedBy`); there is no separate per-sheet uploader in the answer.
- The display title is computed by the API (`BundleTitle.Display`: the first original's `title` metadata, else "Document n · file name", else "Document n"); the tab title is `DocumentTitle.ForTab` ("10423 · Lease agreement").
- The Text tab fetches page text only while the inspector is open on that tab; a page change while it is hidden fetches nothing.
- Repeated metadata keys are joined into one row ("a; b"). A bundle with several originals heads each file's metadata with a "File" row. Pairs stay in stored order, so Tika's technical keys (`pdf.has-xfa` …) can sit among the first six rows.
- The live check turns the page with the toolbar's next button, not Right: after the Text tab is clicked, focus is on that tab, where the arrow keys move between tabs.

## Files

- **Slice 1:** `src/Scrinium.Desktop/` (csproj, `App.axaml`, `Docking/`, `Views/MainWindow.axaml(.cs)`, `Views/Viewer/` → `Views/Documents/`, `Viewer/PdfPageView.cs`, `Viewer/viewer.js`), `src/Scrinium.Client/ViewModels/` (`DocumentViewModel`, `DocumentWorkspaceViewModel`, `MainWindowViewModel`), `third-party/`, `src/Scrinium.Desktop.LiveCheck/` (`--real-window`, `Checks/DockingWebViewCheck.cs`), tests.
- **Slice 2:** `src/Scrinium.Core/Models/` (hit, result), `src/Scrinium.Core/Interfaces/IBundleReader.cs`, `src/Scrinium.Infrastructure/Search/OpenSearch/OpenSearchSearchService.cs`, the bundle reader's repository, `src/Scrinium.API/Endpoints/` (search response, parser), `src/Scrinium.Client/Api/`, `src/Scrinium.SearchBenchmark/`, `docs/benchmarks/`, tests including `Scrinium.Containers.Tests`.
- **Slice 3:** `Views/Documents/`, `Viewer/viewer.js`, `Viewer/pdfjs/` (text layer CSS, `VERSION`), `PdfPageScript.cs`, `Views/Search/` (rows, header, preview), `Views/Shell/NavRail.axaml`, `DocumentViewModel`, `SearchResultItem`, `PreviewViewModel`, `PlannedFeatures.cs`, live checks. VIEW-2: `docker/tika/tika-config.json`, `docker/README.md`, `IPageOcr` and the new `OcrPage` records, `TikaOcr`, `HocrReader`, `OcrWordsKeys`, `OcrTextLayer` (+ the glyphless font resource), `OcrStage`, `RenditionRequestProcessor`, `INGESTION.md` (Ocr stage, §5), `third-party/` (the font's notice), tests.
- **Slice 4:** `Docking/`, `Views/Documents/`, `Views/Search/PreviewPane.axaml`, `DocumentWorkspaceViewModel`, `PlannedFeatures.cs`, live checks.
- **Slice 5:** API endpoints and responses, `Scrinium.Core` readers, repositories, client API and `InspectorViewModel`, `Views/Documents/Inspector*.axaml`, `PreviewPane.axaml`, `PlannedFeatures.cs`, live checks.
- Every slice: `PLAN.md`, `docs/HISTORY.md`.

Well over 5 files per slice: a milestone, as PLAN.md section 0 sets out.

## Out of scope

- Whole-bundle PDF, download and print (ASM-2); it will join page PDFs that already carry the OCR layer. Highlighting hits on thumbnails or previews from the stored word boxes. OCR layers for pages OCR'd before VIEW-2 (no backfill).
- Saved and restored layouts or open tabs across restarts (PREF-1, UI-19's "later"). The concept's Layout buttons (single, split, grid) and "Same search hits in both".
- Editing anything in the inspector: title (TITLE-1), type, tags, fields, access (POC-3, POC-5, POC-7). The access list for Manage (SEC-1).
- People's names for uploaders (needs a directory lookup; see **Open for review**).
- Hits counted per page, and per-page snippets in the Hits tab.
- Facets (POC-6). The WASM head. Changes to the OpenSearch mapping.

## Open for review

1. **Packages.** Approve `Dock.Avalonia`, `Dock.Avalonia.Themes.Fluent` and `Dock.Model.Mvvm` 12.2.0 with their six `Dock.*` dependencies (same author, MIT), all in `Scrinium.Desktop`. Recommended: yes. The client gets its own Dock-free model (`DocumentWorkspaceViewModel`), so the approval's "Desktop only" holds. The alternative is putting `Dock.Model.Mvvm` (no Avalonia) in `Scrinium.Client`, which saves the sync class but ties the view models to Dock.
2. **Dragging tabs on Linux.** Pages survive on Linux, but drag-and-drop docking didn't work on WSLg, and the cause (WSLg or Dock on X11) is unknown. Options:
   - (a) go ahead; you try dragging tabs on a real Linux desktop (VM or hardware, X11 and Wayland) early in slice 1, and if it fails there too, the agent reports it upstream to Dock and Linux users use Open beside, New window and the tab menu until it's fixed;
   - (b) wait for that check before building on Dock;
   - (c) the agent sets up a Linux VM itself (needs a VM tool installed).

   Recommended: (a). The web-view risk, the reason for the spike, is settled on both platforms, and every docking action has a command that works without dragging.

   **Answered 2026-12-22:** the user dragged tabs on a Fedora Hyper-V VM, GNOME on Wayland (the app through XWayland), with the app built and started by `docker/linux-vm.ps1`. Splitting at a pane's edge, floating out of the window, docking back onto a pane's centre and moving between panes all work with Dock's guides; an emptied pane collapses, the search tab can't be dragged or closed, and every page survived. The WSLg failure was WSLg, not Dock: nothing to report upstream. An X11 session is still to be tried (DOCK-2).
3. **Find in the document** uses the server (matching pages, the same rules as search) plus marks on the page from pdf.js's text layer, not pdf.js's own find. pdf.js only ever has the current page, so its find can't count or jump across the document. OK?
4. **Hit counts in the page strip.** The concept shows a number of hits per page. SEARCH-17 gives which pages match, not how many hits each has; counting needs the highlighted text of every matching page (heavy at 1000 pages). Proposed: mark matching pages and number them in find order; real per-page counts become a follow-up item. OK, or should counting be in scope?
5. **Who uploaded.** Only subjects are stored. Proposed: "by you" or "by someone else" until a directory lookup exists (SEC-3's membership interface, or storing the uploader's display name at upload; a new item either way). Or store the display name from the token at upload now (a small schema change)?
6. **Thresholds** for stopping to ask: exact page count above +50 ms p95 at 1M sheets (then a 10,000 lower bound); `inner_hits` above +100 ms p95; 10 open documents above 1.5 GB working set. Adjust if you prefer other limits.
7. **Real-window docking check** (`--real-window`, Windows only, real mouse input). It's the only automated proof that pages survive docking, so it's worth its ~200 lines; the alternative is checking by hand after each docking change.
8. **Linked paging** replaces "linked scrolling" because the viewer shows one page at a time. Continuous scrolling through a document needs ASM-2's whole-bundle PDF or a page list in `viewer.js`, so it's left for later. OK?
9. **Glyphless font** (VIEW-2). Ship Tesseract's `pdf.ttf` (572 bytes, Apache-2.0, from the pinned Tika image's `tessdata`), with its notice in `third-party/`, or have the worker write its own minimal glyphless TrueType font in code (no notice, about 100 lines that need tests). Recommended: ship `pdf.ttf`.
10. **Word boxes as a blob** (VIEW-2) next to the renditions (3–6 KB per dense page), or as a compressed column on `PageTexts` (one transaction with the text, but gigabytes in PostgreSQL at a million scanned pages). Recommended: the blob.
11. **The toolbar toggle** (VIEW-2). The concept has "Selectable OCR text". Proposed: selection is always on, and the toggle becomes **Show OCR text**, which tints the recognized words. Alternatives: drop the toggle; or make it switch selection on and off. OK?
12. **Pages where OCR replaced a sparse text layer** (a scan with a "Page 1" stamp in a text layer; ING-3's 20-character rule). The OCR layer goes on top of the existing one, so the stamp's words appear twice when selecting or finding. Proposed: accept it (rare, harmless). The alternative is to leave such pages without the OCR layer, which loses selection of the scanned text.
13. **Open beside from the search screen** (slice 4). The search tab lives in the main pane. Proposed: the document goes to the beside pane and the main pane stays as it is, so the results stay on the left and documents open on the right. Alternative: the main pane also switches to the last active document, so two documents face each other (concept screen 04) and the search is hidden.
14. **What moves linked documents** (slice 4). Proposed: every page change in a linked document moves the others by the same number of pages, so they keep their offset: keys, buttons, the page box, the strip, find. Alternative: only one-page flips (arrows, PageUp/PageDown) are passed on, and jumps move one document only.
15. **Escape in a floating window** (slice 4). The other keys work there as in the main window. Proposed: Escape brings the main window forward with the search tab active, as Escape does in the main window. Alternative: Escape does nothing in a floating window.
16. **Link toggle** (slice 4). Proposed: a Link pages toggle in each document's toolbar, shown while two or more documents are shown (it works in floating windows too, and costs no extra row). Alternative: the concept's shared compare bar above the panes with one toggle that links every shown document.
17. **Search beside a document** (slice 4, asked during the build, 2026-12-22). Next to a document the search is too narrow for the filter panel, the results and the preview. The user chose: the beside pane acts as the preview. Below about 900 px (built as: while there is a beside pane, or under 640 px; see the deviations), the filter panel and the preview are hidden, the Filters button opens the panel over the results, and a click on a result shows it in the beside pane. Alternative: keep the layout and let the panes scroll.
