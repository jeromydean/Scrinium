# UI-9: Result rows with thumbnail, facts and snippet; search filters

**PLAN item:** Roadmap §1 "Desktop client (first usable version)", UI-9. **Status:** done 2026-12-20 (see docs/HISTORY.md). Reviewed by the user 2026-12-20: the first option of every open question (see **Decisions from review** at the end).

**Goal:** Each search result shows enough to recognize the document without a name: the matching page's thumbnail, `Document <n>`, the facts (page, file name, upload date), and the page text around the match with the matched words highlighted. Screen readers read one label built from the same facts. A filter panel under the search box sets SEARCH-2's filters for the file name, author, file type, document number, upload date and creation date.

**What exists (read before writing code):**
- `SearchHit` already has `DocumentNumber`, `FileName`, `ContentType`, `UploadedAt` and `Snippet` (a list of `SnippetPart(Text, Match)`, or `null` when the page text didn't match). `IScriniumApiClient.SearchAsync` already takes `SearchFilters`. `ScriniumApiClient` already sends every filter as a query parameter. `SearchViewModel` always sends `SearchFilters.None` today.
- `SearchResultItem` is a record `(Title, Detail, SheetId, RootId)`. `Detail` is "Page n · file name". The row template in `MainWindow.axaml` shows `Title` and `Detail` only.
- `ViewerViewModel` loads the thumbnail strip at most `ThumbnailConcurrency` (4) at a time, through `GetThumbnailAsync`, and drops answers for an older bundle with a generation counter. `ThumbnailItem` holds `Image`/`HasFailed`, and `PngBytesToBitmapConverter` shows it. Copy that pattern.
- The API allows a blank `q`. Filters alone then list every bundle they match. It rejects `from` after `to`, a bad number, more than 20 values and values over 200 characters with 400.
- The live check's upload is `scrinium-live-<runId>-check.pdf`. The mock splitter puts the run id into every page's text.

**Decisions already made (don't revisit):**
- **The row** (left to right): the thumbnail (60×85, the same grey placeholder frame as the strip while it loads or after it fails), then three lines:
  1. `Document <n>` (`DocumentTitle`, semi-bold).
  2. The facts: `Page 3 · Invoice.pdf · Uploaded 1 Dec 2026`. A missing file name or upload date drops that part. This stays the `Detail` property.
  3. The snippet: at most 2 lines, trimmed with an ellipsis. Matched parts are semi-bold on a light yellow background (`#FFF3B0`). Runs of whitespace (newlines included) are collapsed to one space. The line is hidden when `Snippet` is `null` or empty, e.g. a hit found only by its file name or a filter.
- **The thumbnail is the matching sheet's** (`SheetId`, the hit's representative), not the bundle's first page. It belongs with the snippet and the page shown in the facts, and double-click already opens the viewer on that sheet.
- **Thumbnails load per page of results.** After each page is appended, its rows' thumbnails load in row order, at most `ThumbnailConcurrency` at a time (the viewer's constant, made `public` and shared). A new search or `Clear` drops the loads still on their way (same generation counter as the results, plus cancellation). A failed load sets `HasFailed` and keeps the placeholder. It never sets `SearchError`. The bytes stay with the row until the list is replaced. This is fine for a first version, but it means a list scrolled to 10,000 rows holds 10,000 thumbnails. That goes into PLAN.md as a follow-up (load only realized rows), not into this task.
- **`SearchResultItem` becomes a `sealed partial class : ObservableObject`**, like `ThumbnailItem`, because `Image` and `HasFailed` change after the row is shown. Its text properties stay get-only and are set in `From`. The existing `SearchResultItemTests` test that compares two records with `Assert.Equal` is rewritten to assert each property, with the same values. No assertion is dropped.
- **Dates:** the upload time is converted to the computer's local time zone before taking the day. `SearchResultItem.From(hit, TimeZoneInfo zone)` is pure. `SearchViewModel` gets `TimeProvider` (constructor injection) and passes `TimeProvider.LocalTimeZone`. The text is English with `CultureInfo.InvariantCulture`, like the rest of the UI: `d MMM yyyy` in the facts, `d MMMM yyyy` in the accessibility label. Filter dates are `DateOnly` days in the same local sense. The server compares them with the UTC day (SEARCH-2), which is off by a few hours near midnight. That goes into PLAN.md as a follow-up, not into this task.
- **Accessibility label:** `SearchResultItem.AccessibleName`, e.g. `Document 10423, page 3, Invoice.pdf, uploaded 1 December 2026`. Missing parts are left out, like in the facts. The snippet is not part of it (too long, and it is visible text a screen reader reaches anyway). The result list's item container gets it as `AutomationProperties.Name` (a style setter on `ListBox#ResultsList > ListBoxItem`). Each filter control gets an `AutomationProperties.Name` too ("File name filter", ...).
- **Snippet rendering:** a small control in `Scrinium.Desktop/Views/`, `SnippetTextBlock : TextBlock`, with a `Parts` styled property (`IReadOnlyList<SnippetPart>?`). When it changes, the control rebuilds `Inlines`: a plain `Run` per text part and a styled `Run` per match. The whitespace collapsing is pure and lives in the client (`SearchResultItem.Snippet` already holds the collapsed parts), so it is tested without Avalonia. No HTML is rendered anywhere.
- **The filter panel:**
  - A `ToggleButton` "Filters" (`x:Name="FiltersButton"`) between Search and Upload shows or hides the panel under the search row. Its text is `Filters (n)` when n filters are set, e.g. `Filters (2)`. A from/to pair counts as one filter.
  - The controls:
    - **File name** (`TextBox`, `fileName`).
    - **Author** (`TextBox`, `author`).
    - **Document number** (`TextBox`, `documentNumber`): one or more whole numbers above 0, separated by commas or spaces, at most 20.
    - **File type**: one `CheckBox` each for PDF, JPEG, PNG and TIFF (`contentType`). The list lives in one place, `SearchFileTypes`, with the label and content type of each. `UploadFileRules` keeps its own extension table. CONV-1 adds rows to both.
    - **Uploaded** from / to and **Created** from / to (`CalendarDatePicker`, `uploadedFrom`, `uploadedTo`, `createdFrom`, `createdTo`).
    - A **Clear filters** button.
  - **Filters apply when the search runs**: the Search button, or Enter in the search box or in any filter text box. Ticking a box or picking a date doesn't search by itself. Clear filters empties every filter and searches again if a search has already answered, so the list matches what the panel shows.
  - **A blank query with filters is allowed.** It lists every bundle the filters match. The search box's placeholder becomes "Search documents". With a blank query and no filters, Search lists everything, as today.
  - **Checked in the client before sending:** a bad document number, more than 20 numbers, and a from date after its to date. Any of these sets `SearchError` (e.g. "Document numbers must be whole numbers above 0, separated by commas.", "The upload 'from' date is after the 'to' date.") and sends no request. Anything else the server rejects comes back as today's `SearchError` from the 400.
  - **Load more reuses what the search sent.** `LoadMoreCommand` sends the query and filters that the current list was searched with, even if the panel changed since.
- **Where the code lives:**
  - `Scrinium.Client/ViewModels/SearchFiltersViewModel.cs`: a new `ObservableObject` with the panel's properties, `ActiveCount`, `Clear()`, and a pure `bool TryBuild(out SearchFilters filters, out string? errorMessage)`.
  - `SearchViewModel.Filters` holds it. `SearchAsync` calls `TryBuild` and keeps the built `SearchFilters` next to `_currentQuery` for `LoadMoreAsync`. A new `ClearFiltersCommand` does the clear-and-search.
  - `SearchFileTypes` lives in `Scrinium.Client/Api/`.
  - No API, server or `SearchFilters` changes.

**Done when:**
- `SearchResultItemTests`:
  - `Detail` with all three facts, without a file name, without an upload date, and with neither.
  - The upload date is taken in the given time zone: `2026-12-01T23:30Z` is "2 Dec 2026" in UTC+2 and "1 Dec 2026" in UTC.
  - `AccessibleName` with all parts and with missing parts.
  - Snippet: `null` and empty stay empty, whitespace and newlines are collapsed across parts, match flags are kept, and `HasSnippet` is set.
  - The rewritten equality test asserts every property.
- `SearchFiltersViewModelTests` (pure, no mocks):
  - Each control maps to its `SearchFilters` property. File name and author are trimmed, and blank means not set.
  - Document numbers split on commas and spaces. An error is returned for letters, for 0, for a negative number and for 21 numbers.
  - A from date after its to date is an error for both pairs. The same day on both sides is allowed.
  - `ActiveCount` counts a date pair once, and `Clear` resets everything to `SearchFilters.None` with a count of 0.
- `SearchViewModelTests` (Moq `IScriniumApiClient`, `FakeTimeProvider` with a set local time zone):
  - The search sends the built filters, and a blank query with filters is sent.
  - A filter error sets `SearchError` and makes no API call.
  - Load more sends the filters of the search, not the panel's later state.
  - Clear filters empties them and searches again, but only after a search has answered.
  - Thumbnails: every row of a page gets its image, at most 4 loads run at once (a `TaskCompletionSource` holds them), a failed load sets `HasFailed` and leaves `SearchError` unset, and a new search drops a late image of the old list.
  - The existing tests are updated to the new constructor without weakening their assertions.
- `MainWindowViewModelTests` and the DI registration (`AddScriniumClient`, or wherever `SearchViewModel` is built) build with the new `TimeProvider` argument.
- `MainWindowTests` (`[AvaloniaFact]`, real clicks and keys):
  - A row shows the thumbnail image, the facts line and the snippet, and the snippet's match run is semi-bold.
  - The row's `ListBoxItem` has the accessible name.
  - Clicking "Filters" shows the panel. Typing a file name, ticking PDF and pressing Enter in the file-name box searches with those filters (Moq verify, because the call is the behavior). The button then reads `Filters (2)`.
  - A from date after its to date shows the error text and makes no search call.
  - Clear filters clears the controls.
  - The screenshot test for search results is updated so its PNG shows the new rows with the panel open.
- `SnippetTextBlockTests` (`Scrinium.Desktop.Tests`, headless): the parts become runs in order, a match is styled, and setting `null` empties it.
- **Live check:** a new `ResultRowCheck` (`-Only result-row`), registered in `Program.Checks`. Against the fresh upload, it checks:
  - The one row's snippet has a matched part containing the run id.
  - Its thumbnail loads (`Image` not null within the usual wait).
  - Its `Detail` reads `Page 1 · <file name> · Uploaded <today>`.
  - Its accessible name is set.
  - Opening the panel and searching for the run id with `PDF` ticked and **Uploaded from** today keeps the row. **Uploaded to** 2000-01-01 shows "No documents found.". Clear filters brings the row back.
  - It saves screenshots of the rows and of the open panel.
  - `SearchAndOpenCheck`'s expected detail is updated to the new facts line.
  - The agent runs the full live check and looks at the screenshots.
- Docs:
  - `docs/ARCHITECTURE.md`: the client paragraph describes the result row, the filter panel and that filters apply on Search.
  - `PLAN.md`: add the follow-ups below.
- Definition of done in AGENTS.md passes.

**Files** (more than the usual 5; most of the logic is in two pure classes):
- `src/Scrinium.Client/`:
  - New: `ViewModels/SearchFiltersViewModel.cs`, `Api/SearchFileTypes.cs`.
  - Changed: `ViewModels/SearchResultItem.cs`, `ViewModels/SearchViewModel.cs`, `ViewModels/ViewerViewModel.cs` (the constant becomes `public`), and `ClientServiceCollectionExtensions.cs` if `TimeProvider` isn't registered yet.
- `src/Scrinium.Desktop/Views/`: `MainWindow.axaml`, new `SnippetTextBlock.cs`.
- `src/Scrinium.Desktop.LiveCheck/`: new `Checks/ResultRowCheck.cs`, `Checks/SearchAndOpenCheck.cs`, `Program.cs`, and `LiveSession.cs` if it needs a helper.
- Tests:
  - `tests/Scrinium.Client.Tests/`: `SearchResultItemTests`, new `SearchFiltersViewModelTests`, `SearchViewModelTests`, `MainWindowViewModelTests`.
  - `tests/Scrinium.Desktop.Tests/`: `MainWindowTests`, new `SnippetTextBlockTests`.
- Copy `ViewerViewModel`'s thumbnail loading and `ThumbnailItem` for the row, `MainWindowViewModelTests` for Moq, and `ThumbnailStripCheck` for the live check.

**Out of scope:**
- The `uploadedBy` and `fileMeta` filters. `uploadedBy` takes Keycloak subjects, which people can't type, and the client doesn't read the signed-in user's subject. `fileMeta` needs the keys and values listed to be usable, which SEARCH-4's facets will do.
- Facet counts (SEARCH-4) and tags (LATER-1).
- Field syntax in the search box (`author:doe`).
- Loading thumbnails only for realized rows, and a thumbnail cache shared with the viewer.
- Remembering filters across restarts.
- Server, API and Solr changes. No new packages.

**New PLAN.md follow-ups:**
- **UI-10** Load result thumbnails only for rows on screen (virtualization-aware), so a long scrolled list doesn't keep every image in memory.
- **SEARCH-6** Date filters by the user's local day: send the time zone (or UTC bounds) so `uploadedFrom`/`uploadedTo` match the day shown in the result row. Today the server uses the UTC day.
- **UI-11** An "Uploaded by" filter: needs the user's own subject from the ID token ("Uploaded by me"), or a server lookup from names to subjects.

**Decisions from review (user, 2026-12-20): the first option of each question below.**
1. **Which filters get controls?** (a) File name, author, document number, file type, upload dates and creation dates; `uploadedBy` and `fileMeta` later. (b) Fewer for a start, e.g. file name, file type and upload dates only. (c) All of them, with a raw `key=value` box for `fileMeta`.
2. **When do filters apply?** (a) When the search runs (Search or Enter). (b) At once on every change (a check box, a date, typing after a short pause).
3. **Which page's thumbnail?** (a) The matching page's. (b) The bundle's first page, whatever matched.
4. **Date format.** (a) English, `1 Dec 2026`, in the local time zone. (b) The operating system's culture and short date format.