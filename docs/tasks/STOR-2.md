# STOR-2: Lean rendition delivery through the API

**PLAN item:** Backlog §2, STOR-2 (replaces decision D11). **Status:** done 2026-12-30. Written 2026-12-24, updated 2026-12-30 (barcode queries from ING-8; the bundle id for AUDIT-1). The user's answers are in **Decisions already made**. One session, no slices. Anything still unclear during the build is decided the way that best fits those decisions and noted under **Decided during build** at the end of this file.

**Goal:** Fetching a stored thumbnail, preview or page PDF costs the API one small database query instead of six, listing a document's pages no longer reads their text or barcodes, and the desktop loads 8 thumbnails at a time instead of 4. Images keep streaming through the API; there are no signed URLs.

**What exists (read before writing code):**
- `BundleReader` (`src/Scrinium.Infrastructure/Services/`):
  - `OpenRenditionAsync` runs six queries before it opens the blob: the sheet, its page text and its barcodes (`SheetRepository.GetByIdAsync` always loads both), then the bundle, its ACL rows and its tags (`BundleRepository.GetByIdAsync`). It uses only the sheet's `SourceFileId` and `SourceIndex`.
  - A missing blob goes on to `CanRenderAsync` and `RequestAsync` (RENDER-1).
  - `GetSheetsAsync` loads the bundle, then `ISheetRepository.GetByBundleAsync`, which reads the text and the barcodes of every page.
- `SheetRepository.GetPageNumbersAsync`: the model to copy. It checks access inside the query (`_context.Acls.Any(a => a.ResourceId == s.BundleId && tokens.Contains(a.PrincipalToken))`) after `PrincipalTokens.Normalize`.
- `BundleSheets(BundleId, DocumentNumber, IReadOnlyList<Sheet> Sheets)` (`src/Scrinium.Core/Models/`). Its two readers, `BundleEndpoints.ToResponse(BundleSheets)` and `SimilarEndpoints.GetSimilarAsync`, use only the sheets' ids and their order.
- The caller's tokens are cached for the access token's lifetime (`PrincipalResolver`), so authentication adds no query to a repeated request.
- `DocumentViewModel.ThumbnailConcurrency` = 4; `ResultThumbnailLoader.Concurrency` is the same constant. The result list, table and grid and the page strip all load through `ResultThumbnailLoader`.
- Tests: `BundleReaderTests` (Moq), `BundleEndpointTests` (the real API over SQLite), `SheetRepositoryTests` with `SqliteTestDatabase` and `InMemoryStorage` (`tests/Scrinium.Ingestion.Tests/`), and `RepositoryTests` (`tests/Scrinium.Containers.Tests/`).

## Decisions already made (don't revisit)

By the user, 2026-12-24:

1. **No signed URLs. Renditions stream through the API, authorized by one query.** This replaces D11 (2026-12-20). The reasons to record:
   - The cost D11 set out to remove was mostly the queries per image, and one query replaces them.
   - Signed URLs need the blob store reachable from every desktop, with its own public address, TLS certificate and firewall rule. Now only the API and the processing worker reach it.
   - A signed URL works for anyone who has it until it expires, whatever happens to the document's access. That is a poor fit for regulated data (D2).
   - The API sees every fetch, so AUDIT-1 can record what was opened, not only which links were handed out.
   - A rendition that isn't stored yet needs the API anyway (RENDER-1).
   - It works with any `IStorageService`, not only S3 stores.

   Accepted cost: image bytes use the API's bandwidth and connections. The API is scaled out by adding instances. Revisit only if a measurement (TEST-6) shows this is the bottleneck.
2. **The page list is fixed in the same task** (`GET /api/bundles/{bundleId}/sheets` and Similar).
3. **8 thumbnails at a time** in the desktop, for the results and the page strip alike.

Settled while writing the spec:

4. **Access is decided inside the query**, with the same rule as today: any ACL row of the sheet's bundle holding one of the caller's tokens, at any level. An unknown sheet and a sheet the caller may not see both give no row, so both still answer 404 with the same detail. Nothing about access is cached, so a revoked user is refused on the next request.
5. **Only the stored-blob path must be one query.** A missing blob keeps its extra queries (`CanRenderAsync`, `AddIfMissingAsync`) and its answers.
6. **`GetSheetsAsync` still loads the bundle** (three small queries, whatever the page count). Only the sheets' query changes.
7. **The HTTP contract doesn't change:** same routes, bodies, status codes, `Retry-After` and `Cache-Control: private, max-age=300`. No batch endpoint, no ETag.
8. **`ISheetRepository.GetByIdAsync` and `GetByBundleAsync` stay as they are.** `GetByIdAsync` has other callers. `GetByBundleAsync` is left without a production caller, but the hierarchy and repository tests check stored state with it.
9. **No new packages, no settings, no EF model change or migration, no index rebuild, no dev stack reset.** The existing indexes serve the query: the primary key of `Sheets`, and `IX_Acls_Direct` and `IX_Acls_FromTag` on the bundle and token.

## Changes

1. **Core.**
   - New `Models/SheetPage.cs`: `public sealed record SheetPage(Identity BundleId, Identity SourceFileId, int SourceIndex)`, "the page of a source file that a sheet shows, and the bundle the sheet is in". Nothing reads `BundleId` yet: it is there so AUDIT-1 can record a view without another query to find the bundle.
   - `ISheetRepository` gains two documented members:
     ```csharp
     Task<SheetPage?> FindVisiblePageAsync(Identity sheetId, IReadOnlyCollection<string> callerTokens, CancellationToken ct = default);
     Task<IReadOnlyList<Identity>> GetIdsInBundleAsync(Identity bundleId, CancellationToken ct = default);
     ```
     - `FindVisiblePageAsync`: `null` when the sheet doesn't exist or its bundle grants none of the tokens. One query; the page text and barcodes aren't read.
     - `GetIdsInBundleAsync`: the ids of a bundle's sheets ordered by position; empty for an empty or unknown bundle. It doesn't check access; the caller has.
     - Both throw `ArgumentNullException` for a null argument.
   - `BundleSheets.Sheets` becomes `IReadOnlyList<Identity> SheetIds` ("in viewing order; page 1 first").

2. **`SheetRepository`.**
   - `FindVisiblePageAsync`: normalize the tokens as `GetPageNumbersAsync` does and return `null` without a query when none are left. Otherwise one `AsNoTracking` query on `Sheets`, filtered by id and the `Acls.Any(...)` condition, projecting to `SheetPage`, with `SingleOrDefaultAsync`.
   - `GetIdsInBundleAsync`: `Where(BundleId)`, `OrderBy(Position)`, `Select(Id)`.

3. **`BundleReader`.**
   - `OpenRenditionAsync`: `FindVisiblePageAsync`; `null` gives `NotFound` before storage is touched. The rest is unchanged, with `CanRenderAsync` and `RequestAsync` taking the `SheetPage` instead of the `Sheet`.
   - `GetSheetsAsync`: `GetIdsInBundleAsync` instead of `GetByBundleAsync`, after the same bundle check.
   - `GetSheetTextAsync` is unchanged: it needs the text.

4. **API.** `BundleEndpoints.ToResponse(BundleSheets)` and `SimilarEndpoints` read `SheetIds`. The JSON is the same.

5. **Client.** `DocumentViewModel.ThumbnailConcurrency` = 8. Update the "e.g. 4 thumbnail downloads" comment in `AuthenticationService`. Page PDF fetching and prefetching don't change.

6. **Docs.**
   - `docs/ARCHITECTURE.md`:
     - Add a row to "Decisions (and why)": **Renditions stream through the API, authorized by one query** (replaces D11, STOR-2), with decision 1's reasons, accepted cost and revisit condition.
     - Remove the D11 row from "Decided changes".
     - In the D14 row, "Views (signed URLs issued)" becomes "Views (renditions served by the API)".
     - In the viewing paragraph, "streamed from SeaweedFS" becomes "streamed from blob storage through the API", and it says the access check and the page lookup are one query.
   - `docs/ARCHITECTURE_REVIEW.md` decision log: keep D11's original text and add "**Replaced 2026-12-24 (STOR-2):** streamed through the API with one lean authorize query." In D14, note that views are recorded when the API serves them, not when a URL is issued. In the package table, drop "D11 signed URLs" from `AWSSDK.S3`'s uses.
   - `README.md`: remove "signed URLs" from the "Next up" sentence.
   - `PLAN.md`:
     - Move STOR-2 to `docs/HISTORY.md` and update **Current focus**.
     - AUDIT-1, STOR-3, STOR-5 and SHARE-1 already follow decision 1 (backlog review, 2026-12-27). AUDIT-1's questions stay open, including whether a thumbnail counts as a view.

## Done when

- **`SheetRepositoryTests`** (SQLite):
  - `FindVisiblePageAsync` returns the bundle, source file and index of a sheet whose bundle grants a caller token, for a later page as well as the first;
  - it returns `null` for a bundle that grants only other tokens, an unknown sheet, no tokens and only blank tokens;
  - after a sheet moves to another bundle, the new bundle's ACL decides and the new bundle's id is returned;
  - after the ACL row is removed, the next call returns `null`;
  - several matching ACL rows for one bundle still give one result;
  - `GetIdsInBundleAsync` returns ids by position for sheets added out of order, leaves out other bundles' sheets, and is empty for an empty and an unknown bundle;
  - null arguments throw `ArgumentNullException`.
- **Query counts**, in a new `BundleReaderQueryTests` in `tests/Scrinium.Ingestion.Tests/`. It uses the real `BundleReader` and repositories over SQLite with `InMemoryStorage`, and a small `CommandRecorder` (an EF `DbCommandInterceptor` that keeps each command's text). `SqliteTestDatabase` gets a way to create a second context with an interceptor; its existing members don't change.
  - `OpenRenditionAsync` for a stored thumbnail runs exactly **one** command, and it mentions neither `PageTexts` nor `PageBarcodes`;
  - `OpenRenditionAsync` for a sheet the caller may not see runs exactly one command and opens no blob;
  - `GetSheetsAsync` runs the same number of commands for 1 page and for 20, and none mentions `PageTexts` or `PageBarcodes`.
- **`BundleReaderTests`:** the rendition and page-list cases are set up through the new members (matching on the caller's tokens) and keep every assertion they have. The "without loading sheets" check verifies `GetIdsInBundleAsync` is never called.
- **`BundleEndpointTests`** and the Similar endpoint tests pass with **no change**, which shows the HTTP contract held.
- **Client:**
  - `ResultThumbnailLoaderTests`: with 10 rows shown, 8 fetches start, and when one finishes the newest waiting row is fetched next. This rewrites the six-row test for the new number, keeps each of its assertions, and renames it to match.
  - `DocumentViewModelTests`' "at most four" test is renamed and shows more thumbnails than the limit (12), so it still proves the cap. No test name or comment still says four.
- **Container tests** (`RepositoryTests`): on PostgreSQL, `FindVisiblePageAsync` finds a visible sheet's page and returns `null` for a hidden and an unknown one, and `GetIdsInBundleAsync` returns position order after a move.
- **Against the dev stack:** `.\docker\e2e-smoke.ps1` passes (it includes RENDER-1's missing-thumbnail check), and the full `.\docker\ui-live-check.ps1` passes, with the screenshots that show thumbnails and pages looked at. No new live check: nothing looks different.
- No document still presents signed URLs for reading as the plan. `git grep -i "signed url"` may still find history, `docs/tasks/`, the review's original findings and D11 row, the new decision row, and the notes on STOR-3's presigned uploads.
- The definition of done in AGENTS.md passes, including `.\docker\container-tests.ps1` (repositories change).

## Files

- Core: `Models/SheetPage.cs` (new), `Models/BundleSheets.cs`, `Interfaces/ISheetRepository.cs`.
- Infrastructure: `Persistence/Repositories/SheetRepository.cs`, `Services/BundleReader.cs`.
- API: `Endpoints/BundleEndpoints.cs`, `Endpoints/SimilarEndpoints.cs`.
- Client: `ViewModels/DocumentViewModel.cs`, `Authentication/AuthenticationService.cs` (comment).
- Tests: `SheetRepositoryTests.cs`, `SqliteTestDatabase.cs`, new `BundleReaderQueryTests.cs` and `CommandRecorder.cs`, `BundleReaderTests.cs`, `ResultThumbnailLoaderTests.cs`, `DocumentViewModelTests.cs`, `RepositoryTests.cs`.
- Docs: `docs/ARCHITECTURE.md`, `docs/ARCHITECTURE_REVIEW.md`, `README.md`, `PLAN.md`, `docs/HISTORY.md`.

## Out of scope

- Signed URLs in any form, including as an option, and a public storage endpoint setting.
- Recording views or "last used" times (AUDIT-1, STOR-5).
- ETags, conditional requests and an HTTP cache in the desktop. The desktop keeps images in memory; the web client (LATER-3) can revisit this.
- A batch endpoint for thumbnails.
- Fewer queries for the bundle itself, the inspector (`GetDetailsAsync`, `GetMetadataAsync`) or a page's text (`GetSheetTextAsync`).
- Load measurements (TEST-6) and rate limiting (OPS-3).
- Upload paths (STOR-3).

## Decided during build

- `ResultThumbnailLoaderTests.Hide_BeforeItsFetchStarts_SkipsTheFetch` showed five rows so that the last one waited; it now shows one more than the limit.
- `README.md` no longer mentioned signed URLs, so it didn't change.
- `e2e-smoke.ps1` fails two checks of the search index that predate SEARCH-24's bundle entries. They have nothing to do with renditions, so the script was left as it is (TEST-16).
