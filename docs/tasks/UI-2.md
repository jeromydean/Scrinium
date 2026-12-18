# UI-2: Search and upload in the desktop client

**PLAN item:** Roadmap §1 "Desktop client (first usable version)", UI-2. **Status:** approved by the user ("implement UI-2", 2026-12-17); done, verified live by the user. Kept as one task (search and upload together) at the user's request, 2026-12-17.

**Goal:** A signed-in user can search their documents from the main window and scroll through the results, loading more as they go. They can also upload files with a file picker or by dropping them on the window, and see each file's upload result.

**Decisions already made (don't revisit):**
- **No server changes and no new packages.** The client calls the existing endpoints:
  - `GET /api/search?q=&offset=&limit=`. An empty `q` matches everything the user may see. `limit` is 1..100, `offset` is 0..10000. The response is camelCase JSON: `total`, `offset`, `limit`, and `hits[]` with `sheetId`, `rootId`, `sequenceNumber` and `rootName`.
  - `POST /api/documents/upload`: multipart with a `file` part (and an optional `bundleId`, which is out of scope here). The response is `{"bundleId": {"value": "<guid>"}}`.

  The file picker (`TopLevel.StorageProvider`) and drag and drop are part of Avalonia already.
- **API client.** Extend `IScriniumApiClient` / `ScriniumApiClient`. Copy the shape of the existing `ProbeAsync` and its tests.
  - **Search:** `SearchAsync(string query, int offset, int limit, CancellationToken)` returns `SearchPage(long Total, int Offset, int Limit, IReadOnlyList<SearchHit> Hits)`, where `SearchHit(Guid SheetId, Guid RootId, int SequenceNumber, string? RootName)`.
    - These are the client's own DTO records in `Scrinium.Client/Api/`. Don't reference `Scrinium.API`.
    - Read the response with `ReadFromJsonAsync` (web defaults, camelCase).
    - Build the query string from `Uri.EscapeDataString` values; no hand-escaped strings.
  - **Upload:** `UploadAsync(Stream content, string fileName, string contentType, CancellationToken)` returns the bundle id as a `Guid`.
    - Send `MultipartFormDataContent` with a `StreamContent` part named `file` that carries the given content type.
    - Read `bundleId` with `JsonDocument`. Accept `{"value": "<guid>"}` and also a plain GUID string, in case the API later serializes `Identity` as a string.
    - Upload calls get their own longer timeout: `UploadTimeout`, 5 minutes, because files can be 50 MB. Cancellation still flows through.
  - **Errors** become `ScriniumApiException(string message, HttpStatusCode? statusCode)`. The message is one fixed English sentence the window can show:
    - 401: "Sign in again: the API didn't accept your sign-in."
    - 403: "Your account has no access to Scrinium documents."
    - 400: the server's text, e.g. "File size exceeds the limit of 50MB." (`ProblemDetails`/plain text: use `detail` if JSON, otherwise the body, trimmed to 300 characters).
    - 404: "Not found."
    - 5xx and anything else: "The API answered with an error (<code>)."
    - `HttpRequestException` or the HttpClient's timeout: "The API cannot be reached."

    The caller's cancellation is rethrown.
- **Checks before uploading.** `UploadFileRules.Check(string fileName, long length)` is pure and returns either the content type or an error sentence. The extension decides the content type:
  - `.pdf` → `application/pdf`
  - `.jpg`/`.jpeg` → `image/jpeg`
  - `.png` → `image/png`
  - `.tif`/`.tiff` → `image/tiff`

  Errors: "Scrinium accepts PDF, JPEG, PNG and TIFF files." for other types; "The file is empty." for 0 bytes; "The file is larger than 50 MB." for anything over 50 MB (the same limit as `UploadValidator`, copied as a constant; don't reference `Scrinium.Core`). A file that fails the check is listed as failed and is never sent. The server still checks file signatures, so its 400 message can still appear.
- **View models (CommunityToolkit.Mvvm).** Keep `MainWindowViewModel` small: it gains two child view models as properties.
  - **`SearchViewModel`** (`IScriniumApiClient`):
    - Properties: `Query`, `Results` (`ObservableCollection<SearchResultItem>`), `Total`, `IsSearching`, `IsLoadingMore`, `SearchError`, `ResultSummary`.
    - `SearchResultItem`: `Title` is `RootName`, or "(unnamed)" when `RootName` is null. `Detail` is "Page {SequenceNumber + 1}". It also carries `SheetId` and `RootId`, kept for UI-1/UI-3.
    - `ResultSummary`: "No documents found." when there are none, otherwise "{Results.Count} of {Total} shown".
    - `SearchCommand` (async) clears `Results` and loads the first page. A new search cancels one that is still running (the toolkit's `CancellationToken` per run, or its own `CancellationTokenSource`), so an older answer never overwrites a newer one.
    - `LoadMoreCommand` (async) loads the next page. It does nothing while a load is running, when every result is already loaded (`Results.Count >= Total`), or when the next `offset` would be over 10000 (the API's limit). In that last case `ResultSummary` adds " (showing the first 10,000)".
    - Page size: `SearchViewModel.PageSize = 50`.
    - `Clear()` empties everything. It runs on sign-out.
  - **`UploadViewModel`** (`IScriniumApiClient`, `IFilePicker`):
    - `PickAndUploadCommand` opens the picker through `IFilePicker.PickFilesAsync(CancellationToken)` and then uploads what was picked.
    - `UploadFilesCommand` (parameter `IReadOnlyList<IUploadSource>`) is what a drop calls.
    - Files upload one after another, never in parallel.
    - `Uploads` is an `ObservableCollection<UploadItem>`. `UploadItem` is an `ObservableObject` with `FileName`, `State` (`Waiting`, `Uploading`, `Done`, `Failed`) and `Message`. On success the message is "Uploaded. It appears in search once it has been indexed." On failure it is the check's or the API's sentence.
    - `IsUploading`. A failed file doesn't stop the rest.
  - **New small interfaces in `Scrinium.Client`** (no Avalonia types):
    - `IUploadSource`: `Name`, `Length` (`long`) and `Task<Stream> OpenReadAsync(CancellationToken)`.
    - `IFilePicker`: `Task<IReadOnlyList<IUploadSource>> PickFilesAsync(CancellationToken)`. It returns an empty list when the user cancels.
  - **`MainWindowViewModel`:**
    - Exposes `Search` and `Upload`.
    - `CanUseDocuments` follows `IsSignedIn`.
    - After a successful sign-in it runs `Search.SearchCommand` once with an empty query, so the user sees their documents right away.
    - On sign-out it calls `Search.Clear()`, and the upload list stays.
- **Desktop.**
  - New `Storage/AvaloniaFilePicker.cs` (`IFilePicker`): `StorageProvider.OpenFilePickerAsync` with `AllowMultiple = true` and a file type filter for the four types. The `TopLevel` is looked up at call time, like `WebViewSignInFlow`.
  - New `Storage/StorageFileUploadSource.cs` (`IUploadSource` over `IStorageFile`). The length comes from `GetBasicPropertiesAsync().Size`; when it is unknown, use 0, and the check then reports an empty file. Correct that by reading the stream length, or say so in the reply if it can't be done.
  - Drag and drop: `DragDrop.AllowDrop="True"` on the window. `DragOver` accepts only file drops (Copy effect). `Drop` turns the dropped items into `StorageFileUploadSource`s and runs `Upload.UploadFilesCommand`. Folders are skipped.
  - The code-behind only translates events into commands; decisions stay in the view models. Register the picker and the upload source factory in `Program.cs`.
- **Window layout** (`MainWindow.axaml`, names for the tests):
  - The top area keeps the status line and the sign-in row as they are.
  - Below it is a search row: `SearchBox` (`TextBox`, Enter runs the search), `SearchButton` and `UploadButton` ("Upload files..."). All three are enabled only when signed in.
  - The middle shows `ResultsList` (a `ListBox` showing `Title` and `Detail` per item), with `ResultSummaryText` and `SearchErrorText` above it.
  - When the list's `ScrollViewer` comes within one viewport height of the end, the code-behind runs `Search.LoadMoreCommand`.
  - The right or bottom shows `UploadsList` (file name, state, message per item).
  - A `DropHint` text, "Drop files here to upload", shows while signed in and the upload list is empty.
  - The "come next" placeholder text is removed.
  - No styling work beyond spacing.

**Done when:**
- `ScriniumApiClientTests` (`RecordingHttpMessageHandler`, no network) cover:
  - The search request URL with escaping: a query containing `&`, space and `ü` gives `api/search?q=...&offset=50&limit=50`.
  - A parsed page with a null `rootName`.
  - The upload request: `POST api/documents/upload`, a multipart `file` part with the file name and content type.
  - The `bundleId` in both shapes.
  - Each error mapping (400 with plain text, 400 with `ProblemDetails`, 401, 403, 404, 500), a connection failure, a timeout, and the caller's cancellation.

  The upload test may need a multipart-aware look at the recorded body; extend `RecordingHttpMessageHandler` to keep the content headers rather than parsing by hand.
- `UploadFileRulesTests`: each allowed extension, in mixed case; an unknown and a missing extension; 0 bytes; exactly 50 MB (allowed); 50 MB + 1 byte.
- `SearchViewModelTests` (Moq `IScriniumApiClient`):
  - The first page fills `Results` and `Total`.
  - `LoadMore` appends the next page with the right `offset`.
  - `LoadMore` does nothing when everything is loaded, and nothing at the 10000 limit (the summary says so).
  - A second search while the first is pending drops the first answer.
  - An API error sets `SearchError` and keeps the old results cleared.
  - `Clear` empties everything.
  - `ResultSummary` texts.
  - "(unnamed)" for a null `RootName`, and "Page 1" for `SequenceNumber` 0.
- `UploadViewModelTests` (Moq `IScriniumApiClient` and `IFilePicker`, in-memory `IUploadSource` fakes):
  - Picked files upload in order.
  - A cancelled picker uploads nothing.
  - A file that fails the check is `Failed` and never sent.
  - An API error marks only that file `Failed` and the next one still uploads.
  - States go `Waiting` → `Uploading` → `Done`.
  - `IsUploading` is true during the run and false after it.
- `MainWindowViewModelTests`: a successful sign-in runs one empty search; sign-out clears the results; `CanUseDocuments` follows sign-in.
- `MainWindowTests` (headless, real clicks and typing where Avalonia's headless platform supports it):
  - Signed out: `SearchBox`, `SearchButton` and `UploadButton` are disabled.
  - Signed in: typing in `SearchBox` and clicking `SearchButton` shows the results in `ResultsList` and the summary.
  - Scrolling `ResultsList` to the end loads the next page (set the `ScrollViewer`'s `Offset` and verify the second `SearchAsync` call with `offset` 50).
  - Clicking `UploadButton` with a mocked `IFilePicker` lists the files in `UploadsList` with their final states.
  - A drop on the window uploads the dropped files. If Avalonia 12's headless platform can't simulate a drop, test the drop handler's logic separately and say so in the reply.
  - `Screenshot_SearchResults_SavesPng` (`screenshots/main-window-search-results.png`, with a few results and one finished upload). The agent opens it and describes it.
- **Live check:** with the dev stack, API and Worker running, sign in as `devuser`, upload a PDF and a PNG with the picker and one more file by dropping it. All three show "Uploaded". After a few seconds a search for the file's name (without the extension, see SEARCH-2) finds it. Scrolling loads more when there are over 50 results; the agent may upload synthetic files with `docker/e2e-smoke.ps1` to get there. The user confirms by eye. Until then the PLAN item stays `(implemented, unverified)`.
- `docs/ARCHITECTURE.md`'s client paragraph mentions search, upload and the `IFilePicker`/`IUploadSource` seam in a sentence.
- Definition of done in AGENTS.md passes.

**Files:**
- `src/Scrinium.Client/`: `IScriniumApiClient.cs`, `ScriniumApiClient.cs`, `ClientServiceCollectionExtensions.cs` (register the view models; the upload timeout), and new:
  - `Api/` (`SearchPage.cs`, `SearchHit.cs`, `ScriniumApiException.cs`)
  - `Uploads/` (`UploadFileRules.cs`, `UploadFileCheck.cs`, `IUploadSource.cs`, `IFilePicker.cs`, `UploadState.cs`)
  - `ViewModels/` (`SearchViewModel.cs`, `SearchResultItem.cs`, `UploadViewModel.cs`, `UploadItem.cs`), plus the changed `MainWindowViewModel.cs`
- `src/Scrinium.Desktop/`: `Views/MainWindow.axaml(.cs)`, `Program.cs`, and new `Storage/AvaloniaFilePicker.cs` and `Storage/StorageFileUploadSource.cs`.
- `tests/Scrinium.Client.Tests/`: `ScriniumApiClientTests.cs`, `RecordingHttpMessageHandler.cs`, `MainWindowViewModelTests.cs`, and new `UploadFileRulesTests.cs`, `SearchViewModelTests.cs`, `UploadViewModelTests.cs`. `tests/Scrinium.Desktop.Tests/MainWindowTests.cs`.
- `docs/ARCHITECTURE.md`, `PLAN.md`.
- Copy `ScriniumApiClientTests` for the HTTP tests and `MainWindowViewModelTests` for the view model tests.

This is well over the usual 5 files because search and upload are one task by the user's choice. Do it in this order and build after each step: API client and its tests → upload rules → `SearchViewModel` → `UploadViewModel` → `MainWindowViewModel` → window and desktop adapters → headless tests.

**Out of scope:**
- Server changes, including SEARCH-2 (a search for `invoice` doesn't find `Invoice.pdf`) and any new endpoints.
- Appending an upload to an existing bundle (`bundleId`).
- Grouping results by bundle, thumbnails and opening a result (UI-1, UI-3).
- Search filters and sorting.
- Upload progress percentages (a state per file is enough), retrying failed uploads, and parallel uploads.
- Uploading folders.
- Refreshing the search automatically after an upload is indexed.
- New packages.