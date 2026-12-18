# Scrinium architecture

Reference material: read when a task touches the overall design, a term you don't know, or a decision you want to change. Current work is in [PLAN.md](../PLAN.md); ingestion rules are in [INGESTION.md](../INGESTION.md).

## Overview

Scrinium is a document management system for desktop (Avalonia) and web (WASM) clients. Each uploaded file is stored once in SeaweedFS as a source file; each of its pages becomes a Sheet, and sheets are grouped in Bundles. Metadata, hierarchy and ACLs live in PostgreSQL, and Solr makes sheets searchable. Search results are filtered by each user's principal tokens, so users only find what they may see.

## Tech stack

- **UI:** C# / Avalonia 12 (Desktop now, WebAssembly later), started (UI-0). Page viewer: bundled pdf.js 6.5.438 in `Avalonia.Controls.WebView` (desktop, UI-3) or the browser (WASM)
- **Backend:** .NET 10 Web API + Worker (outbox processor)
- **Database:** PostgreSQL (metadata, hierarchy, ACLs, outbox; the source of truth)
- **Storage:** SeaweedFS (blobs: each source file once, plus a thumbnail, preview and single-page PDF per page)
- **Search:** Apache Solr (read-only projection of PostgreSQL)
- **Identity:** Keycloak (OIDC; local dev realm in `docker/keycloak/import`)
- **OCR:** Tesseract or similar, planned

## Glossary

| Term | Meaning |
|---|---|
| **Sheet** | One page or frame of a source file: a row in the flat `Sheets` table. Holds `SourceFileId` + `SourceIndex` (which page), `ParentSheetId`, `SequenceNumber`. |
| **Root sheet** | A sheet whose `ParentSheetId` is `NULL`. `SequenceNumber` 0. Starts a bundle, carries its `Name`, and is the only kind of sheet with ACL rows. |
| **Child sheet** | A sheet whose `ParentSheetId` is a root sheet's id. `SequenceNumber` 1 and up. Has no ACL rows: its root decides access. |
| **Bundle** | A root sheet plus every child that points at it (a root alone is a one-page bundle). Not a row or table: identified by the root sheet's id. API parameters named `bundleId` take a root sheet id. |
| **Source file** | A stored file sheets point at (`SourceFiles` table): an original upload, or a PDF conversion of an original without fixed pages (`ConvertedFromId` points at the original). Stored once per content hash. |
| **SourceIndex** | A sheet's 0-based page or frame index within its source file. |
| **SequenceNumber** | A sheet's position in its bundle: 0 for the root, 1.. for children. |
| **Promotion / demotion** | Promotion: a child becomes a root (gets a copy of its old root's ACL; later siblings move up). Demotion: a root without children becomes the last child of another bundle (its ACL rows are deleted). Hierarchies are one level deep. |
| **Rendition** | A pre-rendered form of one page of a source file: thumbnail and preview (images) and page (the single-page PDF viewing copy). Blob key from `RenditionKeys.For(sourceFileId, sourceIndex, kind)`; a cache that can be re-rendered. |
| **Page text** | The extracted text of one page of a source file: a `PageTexts` row keyed by (`SourceFileId`, `SourceIndex`), like a rendition, never by sheet. No row = not extracted yet; empty = the page has no text. Loaded onto `Sheet.PageText` by `SheetRepository` and indexed in Solr as `page_text` on every sheet that has it. Synthetic (from `MockDocumentSplitter`) until OCR. |
| **page_text** | Solr `text_general` field on any sheet document (root or child) whose page text is known. A word search matches it or a root's `name`. |
| **Principal token** | A string that grants access: `user_<sub>`, `role_<realm role>`, `dept_<group>`. Built from JWT claims by `AccessTokens.FromClaims`, stored per resource in the `Acls` table (`PrincipalToken`), and indexed in Solr as `allowed_access_tokens`. The code calls these "access tokens" (`AccessTokens`, `allowed_access_tokens`). |
| **JWT access token** | The bearer token Keycloak issues. **Not** the same thing as a principal token: the API turns a JWT's claims into principal tokens. |
| **ACL** | The `Acls` rows (`ResourceId`, `PrincipalToken`) that say which principal tokens may see a bundle. Only root sheets have rows; a user sees a whole bundle or none of it. |
| **Outbox message** | A row in `OutboxMessages` written in the same transaction as the data it describes. `Type` is an `OutboxMessageTypes` constant; `Payload` is `{"id":"..."}` (`OutboxPayload`). The Worker's `OutboxDispatcher` processes it. |
| **doc_type** | Solr field separating document kinds. Only `sheet` today. |
| **root_id** | Solr field on every sheet document: the id of its root sheet (a root's own id). The access filter joins on it, so it must be a `string` field like `id`. |
| **Blob key** | The SeaweedFS filer key of a stored blob, under `/filer/files/<key>`: a GUID for source files, `<sourceFileId>-<index>-<kind>` for renditions. |
| **Virtual splitting / assembly** | Splitting: one sheet per page of a source file, without cutting the file up. Assembly: building a bundle's PDF on demand by joining each sheet's page rendition, root first, then children by `SequenceNumber`. |
| **Fail closed** | When identity or tokens are missing, deny (401 on upload without a valid bearer token, 403 when the token yields no access tokens; empty search results) rather than allow. |

## Request flow

```mermaid
sequenceDiagram
  participant C as Client
  participant A as API
  participant S as SeaweedFS
  participant P as PostgreSQL
  participant W as Worker
  participant R as Solr
  C->>A: POST /api/documents/upload (JWT)
  A->>A: AccessTokens.FromClaims + UploadValidator
  A->>S: PUT source file once; thumbnail, preview, single-page PDF per page
  A->>P: SourceFile + Sheets + root ACL + outbox messages (one transaction)
  W->>P: poll unprocessed outbox messages
  W->>P: load sheet (+ ACL tokens if it is a root)
  W->>R: index sheet (root_id; tokens on roots only)
  C->>A: search (planned endpoint)
  A->>R: q=... fq=doc_type:sheet fq={!join from=id to=root_id}allowed_access_tokens:(caller's tokens)
```

Viewing goes through `GET /api/bundles/{bundleId}/sheets` (the root, then its children by `SequenceNumber`) and `GET /api/sheets/{sheetId}/renditions/{page|preview|thumbnail}` (streamed from SeaweedFS). Both check the root sheet's ACL in `BundleReader`, and both answer 404, never 403, for a bundle or sheet the caller may not see, so ids can't be probed.

## Components

1. **Client (Avalonia):** user interaction, document viewing and management (in progress). `Scrinium.Client` holds the typed API client and the view models (CommunityToolkit.Mvvm) with no Avalonia reference, so a WASM head can reuse them and they are tested with plain xUnit; `Scrinium.Desktop` holds the Avalonia app, its views and the composition root. `Scrinium.Desktop.Tests` drives the real views on Avalonia's headless platform (`Avalonia.Headless.XUnit`, Skia drawing on) with the API client mocked: clicks are real pointer input, and `ViewCapture.SavePng` writes screenshots to the test output's `screenshots/` folder. It can't cover the real OS window or the WebView. `Scrinium.Desktop.LiveCheck` (TEST-4, run by `docker/ui-live-check.ps1`) drives the same headless window against the running stack instead: the app's real composition with only `ISignInFlow` replaced by a dev token, a fresh upload, real input and screenshots. It is a console tool, not a test project, so `dotnet test` never needs the stack. Sign-in (UI-4) uses `Avalonia.Controls.WebView`'s `WebAuthenticationBroker` (added in UI-4, reused by the viewer in UI-3): Authorization Code + PKCE with the public Keycloak client `scrinium-desktop` in an in-app, non-persistent web dialog, which stops at the redirect URI `http://127.0.0.1/signin-callback` and reads the code from it (no system browser, no listener). `Scrinium.Client` sees it only through `ISignInFlow`; the tokens stay in memory (`InMemoryTokenStore`) and `BearerTokenHandler` adds the access token to every API call. The session is kept alive with the refresh token (UI-6): before a call, `AuthenticationService` (as `IAccessTokenSource`) renews an access token that expires within 60 seconds through `OidcTokenClient`, which reads the token and revocation endpoints from Keycloak's discovery document (the WebView package has no public refresh call). Concurrent calls share one renewal. When Keycloak refuses the refresh token, the session is forgotten and the window asks the user to sign in again; when Keycloak can't be reached, the session is kept and the next call tries again. "Sign out" forgets the tokens at once and then revokes the refresh token (RFC 7009), which ends the Keycloak session. Search and upload (UI-2) live in `SearchViewModel` (pages of 50, loading more as the result list nears its end) and `UploadViewModel` (files checked by `UploadFileRules`, then sent one after another); the view models see files only through `IFilePicker` and `IUploadSource`, which `Scrinium.Desktop` implements over Avalonia's `StorageProvider` and drag and drop. Pages are viewed with a bundled pdf.js: inside `Avalonia.Controls.WebView` on desktop (WebView2 on Windows, WebKitGTK 4.1 on Linux), in the browser for WASM. The viewer (UI-3) opens from a search result inside `MainWindow`: `ViewerViewModel` loads the bundle's sheet list (`GET /api/bundles/{id}/sheets`), downloads each page PDF with the signed-in `HttpClient` (`GET /api/sheets/{id}/renditions/page`, at most 50 MB), prefetches the next 3 pages and the previous one, and keeps 10 in a `PageCache`. Next to the page, a thumbnail strip (UI-1) lists every sheet of the bundle (`ThumbnailItem`, highlighted when current; a click jumps to that page): the thumbnails are downloaded with the same `HttpClient` (`GET /api/sheets/{id}/renditions/thumbnail`, at most 2 MB, 4 at a time, once per opening) and drawn as plain Avalonia images (`PngBytesToBitmapConverter`), not through the web view. `PdfPageView` (`Scrinium.Desktop/Viewer`) hands the bytes to `viewer.js` through `InvokeScript` (`PdfPageScript`, JSON-encoded arguments); the web page has no network access, so the token never reaches web content. pdf.js 6.5.438 (`Viewer/pdfjs/`, Apache 2.0, `VERSION` names the release and the zip's SHA-256) is loaded as described under Decisions; the web view may only show `Viewer/viewer.html`. pdf.js's optional files (VIEW-1: `wasm/` JPX and JBIG2 decoders, `standard_fonts/`, `cmaps/`, from the same release) come the same way, on demand: `viewer.js` passes its own `BinaryDataFactory` to `getDocument`, posts `asset:<id>:<kind>:<filename>`, and `PdfPageView` answers with the file's bytes (`assetLoaded`) or `assetFailed` after `PdfAssetRequest` has checked the name (three folders, plain file names, fixed extensions, at most 16 MB). The page keeps each file for its lifetime.
2. **API:** validates uploads, coordinates SeaweedFS writes, and writes metadata, ACLs and outbox messages in one PostgreSQL transaction. Never writes to Solr.
3. **Worker:** polls the outbox and updates Solr (`OutboxDispatcher` + one handler per message type). Failed messages are retried up to `OutboxDispatcher.MaxAttempts`. Before its first batch it adds the explicit Solr fields (`SolrSchemaInitializer`, fields in `SolrSchema.RequiredFields`) and dispatches nothing until that succeeds.
4. **PostgreSQL:** the single source of truth for metadata, hierarchy, ACLs and the outbox.
5. **SeaweedFS:** blob storage, accessed through the filer's plain HTTP API.
6. **Solr:** a read-only projection; can always be rebuilt from PostgreSQL.

## Decisions (and why)

Change one of these only with the user's agreement; record the new decision here.

| Decision | Why |
|---|---|
| **SeaweedFS for blobs** (not MinIO) | Built for very many small files (pages, previews, thumbnails) with O(1) disk seeks; scales out by adding volume servers; plain HTTP PUT/GET/DELETE through the filer, so no S3 SDK; Apache 2.0 (MinIO moved to AGPL). |
| **Solr for search** (not Elasticsearch/OpenSearch or PostgreSQL full-text) | Team familiarity; Apache 2.0; cached filter queries (`fq`) make token-based ACL filtering fast at index level; keeps full-text/OCR search load off the transactional database. |
| **PostgreSQL is the source of truth; Solr is a projection** | One place decides what exists and who may see it; the index can be rebuilt at any time. |
| **Transactional outbox** | The database and the index can't share a transaction. Writing the outbox message in the same transaction as the data guarantees the index catches up, without fragile dual writes. |
| **Explicit Solr fields, added by the Worker through the Schema API** (not schemaless guessing, not a hand-maintained managed-schema file) | Schemaless Solr guesses a type from the first value it sees and made `root_id` tokenized text, so the `{!join from=id to=root_id}` access filter never matched. The Worker is the only writer to Solr, so it adds missing fields before indexing anything; this works for any core, in dev or production. A field that already exists with another type stops the Worker (an error each poll) instead of being changed, because Solr can't retype a field that holds documents: clear the core and re-index from PostgreSQL. |\n| **Principal tokens in the index** | Filtering inside the search (not after it) prevents leaking results and keeps paging and counts correct. |
| **ACLs on root sheets only; search joins sheets to their root** | A user sees a whole bundle or none of it, never page 2 alone. Each Solr document holds only its own sheet's fields; an ACL change re-indexes just the root, and a move re-indexes just the moved sheets. Cost: the join needs a root and its children in the same core or shard (route by `root_id` if Solr is ever sharded). |
| **Flat `Sheets` table; bundle = root sheet + children** (INGESTION.md §4) | Lets users re-organize freely by promoting and demoting sheets, with no separate bundle table to keep in step. |
| **Sheets point into stored source files** (`SourceFileId` + `SourceIndex`) | The upload is stored once and unchanged (users can get the original back); provenance never changes when sheets move; no per-page copies. Files without fixed pages get a stored PDF conversion that sheets point at instead. |
| **Pre-rendered renditions keyed by page, not by sheet** | Thumbnails are viewed far more often than made; rendering a grid on demand costs much more than the storage. Keying by (source file, index) means re-organizing never touches them. |
| **Viewing copy is a single-page PDF per page** (not a high-res image) | Reading one page out of a large source file on every view is slow, so each page gets a stored viewing copy. As PDF it stays vector and sharp at any zoom, keeps the text layer, and is usually far smaller than a 200–300 DPI image; image frames are wrapped losslessly, so the viewer handles one format. Bundles are flipped through page by page and assembled by joining these files. |
| **Viewer: bundled pdf.js in `Avalonia.Controls.WebView`** (desktop) / the browser (WASM) | One viewer for Windows, Linux and web. pdf.js (Apache 2.0) is shipped with the app because the webviews' built-in PDF viewers differ, and WebKitGTK's can be disabled at build or run time. **Free only:** `Avalonia.Controls.WebView` is MIT from Avalonia 11.4/12 on (it was a paid Accelerate feature before), so the client must use Avalonia 11.4 or later and no Accelerate packages. Linux needs GTK 3, WebKitGTK 4.1 and libsoup 3. Fallback if the webview fails: PDFium rendering to images in the desktop client. |
| **Viewer loading (UI-3): pdf.js passed in as text, worker code on the page's thread** | `Avalonia.Controls.WebView` can't serve responses (its `WebResourceRequested` only edits request headers), and a local HTTP listener was avoided (UI-4). So `viewer.html` is opened from `file://` with a strict CSP (no network origins), the app reads `pdf.mjs` and `pdf.worker.mjs` and passes their text in through `InvokeScript`, and the page imports them from `blob:` URLs. A module worker (and a classic one: pdf.js uses `import.meta`) won't start from this opaque origin in WebView2, so pdf.js runs its worker code on the page's thread through `globalThis.pdfjsWorker`. That is fine for single-page PDFs; the web view runs in its own process, so the app's UI thread is never blocked. Checked in a spike and through `PdfPageView` on Windows (WebView2), 2026-12-17. Not yet checked on WebKitGTK. **CSP (VIEW-1, 2026-12-18):** `script-src 'self' blob: 'wasm-unsafe-eval'`. pdf.js's JPX and JBIG2 decoders are WebAssembly, and `WebAssembly.instantiate` needs `'wasm-unsafe-eval'`. It allows compiling WebAssembly only, not `eval` or `new Function` (`isEvalSupported: false` stays), and still no network origins. Not loaded: ICC colour profiles (`qcms_bg.wasm`). pdf.js 6.5 loads that file only by fetching it synchronously from a URL, so ICC-based colours use pdf.js's built-in conversion. |
| **xUnit v3 3.2.2 in every test project** (not 4.x yet) | One xUnit across the repo, and v3 is what `Avalonia.Headless.XUnit` (headless window tests, UI-5) needs. Its 12.2.2 release accepts `xunit.v3` 3.2.2 up to but not including 4.0, so all projects stay on 3.2.2 and move to 4.x together once Avalonia allows it. |
| **Keycloak (OIDC)** | Standard tokens; realm roles and groups map directly onto `role_` and `dept_` principal tokens. |
| **Desktop session renewed on demand** (UI-6): before an API call, no timer, no retry after a 401; dev realm: 1 h access tokens, 2 h idle, 10 h maximum session | Decided with the user 2026-12-18. Renewing when a call needs a token also works after sleep or hibernation, when timers don't fire, and an unused app then makes no calls, so Keycloak's idle timeout really means "idle". A request that got a 401 isn't sent again because an upload's body can't be sent twice. A refresh token lives only until the session's idle timeout, so the idle timeout must be longer than the access token's lifetime (Keycloak's default 30 minutes was shorter than the realm's 1 hour, so no renewal could succeed). The session is kept in memory only; keeping it across restarts is UI-8, still undecided. |
| **Desktop sign-in in an in-app web dialog** (`WebAuthenticationBroker`, `NativeWebDialog` mode, `NonPersistent`), not the system browser | Decided with the user 2026-12-17. RFC 8252 advises against embedded user agents, but Scrinium is a first-party app signing in to its own Keycloak, so the app seeing the login page is acceptable. The dialog needs no loopback listener, keeps the user in the app, and a non-persistent session makes "Sign out" real and switching users easy. If an identity provider ever rejects embedded web views, switch to `WebAuthenticatorMode.Browser` (system browser + loopback listener) from the same package. |
| **Fail closed** | A missing identity must never widen access. |
| **`Identity` record wrapping `Guid`** | Type safety for ids across layers; EF value conversion keeps the schema plain `uuid`. |
| **Pinned container versions** | Reproducible dev environments (versions in `docker-compose.yml`). Postgres uses a named volume because NTFS bind mounts break `initdb`. |

An earlier prototype used MinIO, Apache Tika, Gotenberg and Redis. Don't reintroduce them without a new decision above.
