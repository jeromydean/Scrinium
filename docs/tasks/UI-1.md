# UI-1: Bundle browsing with thumbnails in the desktop client

**PLAN item:** Roadmap §1 "Desktop client (first usable version)", UI-1. **Status:** approved by the user (2026-12-18): thumbnail strip inside the viewer; the uploads panel stays as it is (the draft's default; question 2 not answered otherwise).

**Goal:** While a bundle is open in the viewer, the user sees a strip of thumbnails of all its sheets, in bundle order. The current page is highlighted, and clicking a thumbnail jumps to that page.

**Decisions already made (don't revisit):**
- **No server changes.** The client uses ASM-1's endpoints, as UI-3 does:
  - `GET /api/bundles/{bundleId}/sheets` (already loaded by `ViewerViewModel`), root first, then children by `SequenceNumber`.
  - `GET /api/sheets/{sheetId}/renditions/thumbnail` → a PNG (the mock splitter makes 150x212). A 404 means "not there, not yours, or rendition not available".
- **The client downloads the thumbnails** with its signed-in `HttpClient`, like the page PDFs. No web view is involved: thumbnails are plain Avalonia `Image` controls.
- **API client** (extend `IScriniumApiClient`/`ScriniumApiClient`; copy `GetPagePdfAsync` and its tests):
  - `GetThumbnailAsync(Guid sheetId, CancellationToken)` returns the bytes (`byte[]`).
  - Refuses a response over 2 MB (`MaxThumbnailBytes`) with a `ScriniumApiException`, reusing the bounded read `GetPagePdfAsync` already has (share it; don't copy it).
  - Path built from `Uri.EscapeDataString` values. Errors use the existing `ScriniumApiException` sentences; a 404 gets "This thumbnail isn't available."
- **View model** (all in `Scrinium.Client`, no Avalonia reference):
  - New `ThumbnailItem` (`ViewModels/ThumbnailItem.cs`, `ObservableObject`): `SheetId`, `Index`, `PageNumber` (1-based, shown under the image), `Image` (`byte[]?`, `null` until loaded or when it failed), `IsCurrent`, `HasFailed`.
  - `ViewerViewModel` gains:
    - `Thumbnails` (`ObservableCollection<ThumbnailItem>`), filled from the sheet list when a bundle opens, and emptied on Close and when another bundle opens.
    - `GoToPageCommand(ThumbnailItem)`: shows that page, with the same prefetch, cache and stale-answer rules as Next/Previous (it reuses the existing `ShowAsync`).
    - Exactly one item has `IsCurrent` (the shown page); it moves with every page change, whichever command changed it.
  - **Loading:** after the sheet list arrives, thumbnails are fetched in bundle order, at most 4 at a time (`ThumbnailConcurrency`), in the background. Page PDFs are not slowed by them in any way the user notices: the current page's fetch starts first.
    - Thumbnails are kept only while their bundle is open (no cache across bundles). Each is fetched at most once per opening.
    - A failed thumbnail sets `HasFailed` and is not retried while the bundle stays open. Failures never set `PageError`.
  - **Stale answers:** opening another bundle or closing cancels outstanding thumbnail fetches, and an answer for an older bundle is dropped (the existing generation counter).
- **Where it shows:** inside the existing `ViewerPanel` in `MainWindow`, as a vertical strip to the left of the page (about 170 px wide, its own scroll bar). Each entry: the image (or a plain placeholder box while loading or when failed) and "Page n" under it. The current entry is highlighted and scrolled into view when the page changes by buttons or keys.
  - Clicking an entry jumps to that page. The viewer's keys (Left/Right, PageUp/PageDown, Home/End, Escape) keep working after a click, so the strip must not keep them for itself.
  - **Decoding** happens in `Scrinium.Desktop`: a small value converter (`Viewer/PngBytesToBitmapConverter.cs`) turns `byte[]` into an Avalonia `Bitmap`, and returns `null` (placeholder shown) for bytes that don't decode. Catch only the specific exception types that bad bytes are found to throw, and test it with garbage bytes.

**Done when:**
- **`ScriniumApiClientTests`:** `GetThumbnailAsync`: path and escaping, bytes on 200, "This thumbnail isn't available." on 404, 401/403/5xx messages, a response over 2 MB refused (by `Content-Length`, and by reading when the length is missing), caller cancellation rethrown.
- **`ViewerViewModelTests`** (Moq `IScriniumApiClient`):
  - opening fills `Thumbnails` in bundle order with page numbers, and marks the opened sheet `IsCurrent`
  - every thumbnail is fetched exactly once, and never more than 4 at once
  - Next/Previous/First/Last and `GoToPageCommand` move `IsCurrent`; `GoToPageCommand` shows that page's PDF and label
  - a failed thumbnail sets `HasFailed`, leaves `PageError` unset, and the others still load
  - Close and opening another bundle empty `Thumbnails`, cancel outstanding thumbnail fetches, and drop late answers
  - a failed sheet list leaves `Thumbnails` empty.
- **`PngBytesToBitmapConverterTests`** (headless): a real PNG decodes to a bitmap of its size; garbage bytes and `null` give `null`.
- **`MainWindowTests`** (headless; real clicks and keys):
  - opening a result shows one thumbnail entry per sheet, with "Page n" labels
  - a real click on the third entry shows "Page 3 of n" and highlights that entry
  - after the click, Right still flips to the next page
  - screenshot `main-window-viewer-thumbnails.png` (checked by the agent: strip, highlight, images drawn).
  - Test thumbnails are real PNGs made in the test (e.g. rendered with Avalonia), not checked-in files.
- **Live check:**
  - *Agent:* the stack is running and the app launches without errors.
  - *User, on Windows:* open a smoke-test upload, see the blue and green thumbnails of its two pages, click the second one and see "Page 2 of 2", then flip back with Left.
- `docs/ARCHITECTURE.md`: the client paragraph mentions the thumbnail strip and how thumbnails are fetched.
- Definition of done in AGENTS.md passes.

**Files:**
- `src/Scrinium.Client/`: `IScriniumApiClient.cs`, `ScriniumApiClient.cs`, `ViewModels/ViewerViewModel.cs`, `ViewModels/ThumbnailItem.cs` (new)
- `src/Scrinium.Desktop/`: `Views/MainWindow.axaml(.cs)`, `Viewer/PngBytesToBitmapConverter.cs` (new)
- Tests: `tests/Scrinium.Client.Tests/ScriniumApiClientTests.cs`, `ViewerViewModelTests.cs`; `tests/Scrinium.Desktop.Tests/MainWindowTests.cs`, `Viewer/PngBytesToBitmapConverterTests.cs` (new)
- `docs/ARCHITECTURE.md`, `PLAN.md`.

**Out of scope:**
- Promote, demote, reorder or drag and drop of sheets (API-1 and later).
- Thumbnails in the search result list.
- Loading only the thumbnails scrolled into view (fine for the bundle sizes we have; a follow-up if large bundles show it's needed).
- A thumbnail cache across bundles or across restarts.
- Hiding or resizing the uploads panel or the strip.
- Any server change, new NuGet packages, WASM.

**Notes from implementing (2026-12-18):**
- `GetPagePdfAsync` and `GetThumbnailAsync` share one download (`GetRenditionAsync` with an internal `RenditionLimits`).
- Avalonia throws `ArgumentException` ("Unable to load bitmap from provided data") for empty or non-image bytes; the converter catches only that (checked with a throwaway probe test).
- The strip is an `ItemsControl` with a `VirtualizingStackPanel` in a `ScrollViewer`; the buttons are `Focusable="False"` so the viewer panel keeps the keys (mutation-checked: making them focusable fails the arrow-key test).
- `dotnet format` again added `[Obsolete]` to a test helper calling the obsolete `Bitmap.Save(Stream)`; removed it and used the overload with `PngBitmapEncoderOptions`.
- Live check, automated at the user's request: the dev stack runs on Podman (the agent first looked for `docker` and wrongly concluded it couldn't run; now noted in AGENTS.md). With the stack, API and Worker running and `e2e-smoke.ps1` passed, a headless run of the real `MainWindow` against the live API showed both server thumbnails (centre pixels light blue (173,216,230) and light green (144,238,144)), a click on page 2 showed "Page 2 of 2" with a real PDF, and Left went back to "Page 1 of 2".

**Questions for the user (answered 2026-12-18):**
1. **Placement.** This draft puts a thumbnail strip inside the viewer, next to the page. The alternative is a separate bundle view: a grid of thumbnails you open first, then click into the page viewer. The grid suits promote/demote (API-1) better later; the strip is smaller and keeps one screen. Strip now, grid later?
2. **Space.** With the uploads panel (300 px) on the right and the strip on the left, the page is narrow at the default 900 px window width. Accept that for now, or also hide the uploads panel while the viewer is open?