# ASM-1: Bundle sheet list and sheet renditions over the API

**PLAN item:** Roadmap §1 "Desktop client (first usable version)", ASM-1. **Status:** done (2026-12-17).

**Goal:** A signed-in client can ask for a bundle's sheets in viewing order and download any sheet's page PDF, preview or thumbnail, but only for bundles whose root ACL grants one of the caller's tokens. UI-3 (viewer) and UI-1 (thumbnails) build on these two endpoints.

**Decisions already made (don't revisit):**
- **Two endpoints**, both `RequireAuthorization()`, mapped in a new `Endpoints/BundleEndpoints.cs` (`MapBundleEndpoints`, called in `Program.cs`). Copy the shape of `SearchEndpoints`.
  - `GET /api/bundles/{bundleId:guid}/sheets` returns 200 with camelCase JSON:

    `{ "bundleId": "<guid>", "name": "Invoice.pdf", "sheets": [ { "sheetId": "<guid>", "sequenceNumber": 0 }, { "sheetId": "<guid>", "sequenceNumber": 1 } ] }`

    The root comes first, then its children ordered by `SequenceNumber`. The ids are plain GUID strings, like the search API's. The response records are `BundleSheetsResponse` and `BundleSheetResponse`.
  - `GET /api/sheets/{sheetId:guid}/renditions/{kind}` streams the blob.
    - `kind` is `page`, `preview` or `thumbnail`, case-insensitive. The names match `RenditionKeys`' suffixes.
    - The `Content-Type` is the one SeaweedFS stored: `application/pdf` for pages, and the image type for previews and thumbnails. The image type isn't fixed: ING-1 may write JPEG.
    - `Content-Length` is set when known.
    - Headers include `Cache-Control: private, max-age=300`. Renditions rarely change, but access can be revoked, so a short private cache is enough.
- **Status codes:**
  - **401:** no valid token (the framework does this).
  - **403:** the caller has no access tokens at all. This is the same `Results.Problem` as search and upload, and nothing is looked up.
  - **404:** the bundle or sheet doesn't exist, **or the caller may not see it**. A user can't tell "not there" from "not yours", so ids can't be probed. The body is a `ProblemDetails` with the same detail for both cases.
  - **404 also** for a `bundleId` that names a child sheet, because `bundleId` takes a root id (ARCHITECTURE.md glossary). The body says it is not a bundle. Only a caller who can see the bundle gets this message; anyone else gets the plain 404.
  - **404** when the rendition blob is missing in SeaweedFS. Renditions are a cache, and re-rendering is RENDER-1. The detail says the rendition isn't available.
  - **400:** an unknown `kind`. The detail lists the three allowed names.
- **Access rule:** a sheet's access is its root's. Load the root's ACL tokens (`ISheetRepository.GetByIdAsync` fills `AllowedAccessTokens` on roots) and use `AccessTokens.Grants`. No new ACL code.
- **The decisions live in a service, not in the endpoint.** New `IBundleReader` in `Scrinium.Core/Interfaces`, implemented by `BundleReader` in `Scrinium.Infrastructure/Services`. It is built from `ISheetRepository` and `IStorageService` and registered as scoped in `Program.cs`.
  - `GetSheetsAsync(Identity bundleId, IReadOnlyList<string> callerTokens, CancellationToken)` returns a `BundleSheetsResult`: `Found(BundleSheets)`, `NotFound` or `NotABundle`.
  - `OpenRenditionAsync(Identity sheetId, RenditionKind kind, IReadOnlyList<string> callerTokens, CancellationToken)` returns a `RenditionResult`: `Found(StoredBlob)`, `NotFound` or `RenditionMissing`.
  - These are small records/enums in `Scrinium.Core/Models`. The endpoint only maps results to HTTP.
  - The service checks access before it touches storage.
- **Storage:** `IStorageService.DownloadBlobAsync` (no callers today) is replaced by `OpenBlobAsync(string blobKey, CancellationToken)`. It returns `StoredBlob?`, a record of `Stream Content`, `string? ContentType` and `long? Length`, and `null` when SeaweedFS answers 404. Other errors still throw.
  - `SeaweedFSStorageService` reads the headers with `ResponseHeadersRead` and doesn't buffer the body. The returned stream owns the response, so disposing the stream disposes the response.
  - The endpoint hands the stream to `Results.Stream`, which disposes it.
- **Kind parsing:** `RenditionKeys.TryParseKind(string? text, out RenditionKind kind)` is pure and lives in Core. It uses the same suffix names that `RenditionKeys.For` writes, from one shared mapping, so they can't drift apart.
- **No new packages and no database changes.** The repository methods needed exist: `GetByIdAsync` and `GetChildrenAsync`.

**Done when:**
- **`RenditionKeysTests`:**
  - `TryParseKind` accepts `page`, `preview` and `thumbnail` in mixed case.
  - It rejects `""`, `null`, `pages` and `Page ` (trailing space).
  - Every `RenditionKind` round-trips through `For`'s suffix and `TryParseKind`.
- **`BundleReaderTests`** (Moq `ISheetRepository` and `IStorageService`; copy `OutboxDispatcherTests`):
  - **Sheet list:**
    - root then children in order, with the name
    - a one-page bundle (root only)
    - an unknown id gives `NotFound`
    - a root whose ACL shares no token with the caller gives `NotFound`, and the children are never loaded
    - a child id gives `NotABundle` when the caller may see its root, and `NotFound` when not
  - **Rendition:**
    - for a root sheet and for a child sheet (the access check uses the root), it opens the key `RenditionKeys.For(sheet.SourceFileId, sheet.SourceIndex, kind)`
    - no access gives `NotFound`, and storage is never called
    - a missing blob gives `RenditionMissing`
    - an unknown sheet gives `NotFound`
- **`SeaweedFSStorageServiceTests`** (fake handler, no network):
  - `OpenBlobAsync` returns the content type, length and bytes on 200, and `null` on 404
  - 500 throws `HttpRequestException`
  - the request path escapes the key
- **`BundleEndpointTests`** (copy `SearchEndpointTests`: `ScriniumApiFactory` with SQLite and mocked storage; sheets and ACL rows seeded in the database):
  - **Sheet list:**
    - 401 without a token
    - 403 for a token without id, role or department claims
    - 200 with the JSON shape above for the dev user's own bundle
    - 404 for another user's bundle, for an unknown id, and for a child id (with the "not a bundle" detail)
    - 404 for a non-GUID id (route constraint)
  - **Renditions:**
    - 200 with the stored bytes and `Content-Type` for `page`, `preview` and `thumbnail`
    - `Cache-Control` set
    - a child sheet works through its root's ACL
    - 400 for `kind=original`
    - 404 for no access, an unknown sheet, and a missing blob
- **Live check** (the agent, with the stack running, PowerShell and `docker/get-dev-token.ps1`):
  1. Upload with `docker/e2e-smoke.ps1`.
  2. `GET /api/bundles/<bundleId>/sheets` lists both sheets in order.
  3. Each sheet's `page` downloads as a PDF that a real reader opens, and its `thumbnail` as a PNG.
  4. A token of another dev user without access gets 404, if the dev realm has such a user. If not, the agent says so, and the tests cover it.
- `docs/ARCHITECTURE.md`: the request-flow section names the two endpoints and the 404-for-no-access rule in a sentence. API-1's PLAN line drops "bundle browsing endpoints" (done here) and keeps promote/demote.
- Definition of done in AGENTS.md passes.

**Files:**
- `src/Scrinium.Core/`:
  - `Interfaces/IBundleReader.cs` (new)
  - `Interfaces/IStorageService.cs`
  - `Ingestion/RenditionKeys.cs`
  - new in `Models/`: `BundleSheets.cs`, `BundleSheetsResult.cs`, `RenditionResult.cs`, `StoredBlob.cs`
- `src/Scrinium.Infrastructure/`: `Services/BundleReader.cs` (new), `Storage/SeaweedFS/SeaweedFSStorageService.cs`
- `src/Scrinium.API/`:
  - `Endpoints/BundleEndpoints.cs` (new)
  - `Endpoints/BundleSheetsResponse.cs` (new)
  - `Endpoints/BundleSheetResponse.cs` (new)
  - `Program.cs`
- Tests:
  - `tests/Scrinium.Core.Tests/RenditionKeysTests.cs`
  - `tests/Scrinium.Infrastructure.Tests/BundleReaderTests.cs` (new) and `SeaweedFSStorageServiceTests.cs`
  - `tests/Scrinium.API.Tests/BundleEndpointTests.cs` (new)
- `docs/ARCHITECTURE.md`, `PLAN.md`.

**Out of scope:**
- Client code: an API client method or view model for these endpoints. That comes with UI-3 and UI-1.
- Whole-bundle PDF and original-file download (ASM-2).
- Re-rendering a missing rendition (RENDER-1).
- Range requests, ETags, and thumbnails of several sheets in one call.
- Promote/demote endpoints (API-1).
- Any change to how ACLs are stored.
- New packages.