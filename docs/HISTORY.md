# Scrinium history

Completed work and past hand-off notes, moved out of [PLAN.md](../PLAN.md) so it stays short. Not read by default; newest first. Add an entry when you move finished items here.

## 2026-12-17: TEXT-1 page text, stored, indexed and searchable (TEXT-2 folded in)

- [x] **TEXT-1** (spec: `docs/tasks/TEXT-1.md`) `PageText` entity and `PageTexts` table keyed by (`SourceFileId`, `SourceIndex`), FK to `SourceFiles` (cascade), migration `AddPageTexts`. `PageRenditions` gained `string? Text`; `MockDocumentSplitter` writes `Synthetic page text: page <n> of <count> of <fileName>.` (`SyntheticText`). `DocumentIngestionService` saves one row per page with non-null text via `ISourceFileRepository.AddPageTextsAsync`, in the upload transaction; a re-upload reuses the stored rows. `Sheet.PageText`/`SetPageText` (not on the `Sheets` row) is loaded by `SheetRepository.GetByIdAsync` and `GetChildrenAsync`. Solr: `page_text` (`text_general`) in `SolrSchema.RequiredFields`, written for any sheet whose text is not null. Search: `SolrQuery.BuildFieldsQuery` gives `name:(a AND b) OR page_text:(a AND b)` (blank -> `*:*`), so a word query also finds child pages. Tests: `PageTextTests`, `SheetTests.SetPageText_*`, `MockDocumentSplitterTests`, `DocumentIngestionIntegrationTests` (`StoresEachPagesText`, `PageWithNullText_StoresNoRowForThatPage`, `SameFileTwice_StoresNoDuplicatePageTexts`), `SheetRepositoryTests` (`GetByIdAsync_PageHasText_SetsPageText`, `GetByIdAsync_PageWithoutTextRow_LeavesPageTextNull`, `GetChildrenAsync_SomePagesHaveText_SetsEachChildsPageText`), `SolrSearchServiceTests` (page_text posted/omitted for root and child; query covers both fields), `SolrSchemaTests`, `SolrQueryTests.BuildFieldsQuery_*`. Verified live: migration applied to the dev database; `docker/e2e-smoke.ps1` passes, with both Solr documents carrying a `page_text` holding the file name and `q=<run id>` returning both sheets (root and child) with the root's `rootName`. Existing Solr documents lack `page_text` until re-indexed (out of scope).

## 2026-12-17: SEARCH-1 search API endpoint

- [x] **SEARCH-1** `GET /api/search?q=&offset=&limit=` (spec: `docs/tasks/SEARCH-1.md`). Requires authentication; 403 without access tokens (no search); 400 for `offset` outside 0..10000, `limit` outside 1..100, non-digit values, or `q` over 500 characters. `ISearchService.SearchSheetsAsync(query, tokens, offset, limit)` returns `SheetSearchResult(Total, Hits)`; `SheetSearchHit` gained `RootName`. `SolrSearchService` queries `name` instead of `_text_` (the core has no copy fields, so `_text_` never matched), sends `start`/`rows`/`sort=score desc,root_id asc,sequence_number asc`/`fl`, reads `numFound`, and fills child hits' root names with one `id:(...)` lookup per page. Response: `{ total, offset, limit, hits: [{ sheetId, rootId, sequenceNumber, rootName }] }` with plain GUID strings. Tests: `SearchEndpointTests` (401; 403 without searching; tokens/query/paging passed through; defaults 0/20; max 10000/100 accepted; response shape; invalid paging and long `q` -> 400), `SolrSearchServiceTests` (name query, paging/sort/fl, `numFound`, root names with and without lookup, missing root, no tokens, invalid offset/limit), `SolrQueryTests` (`BuildSelectUrl` paging parameters, `BuildIdQuery`). Verified live: `docker/e2e-smoke.ps1` finds the upload by its run id (1 hit, the root, `rootName` = file name) and lists both sheets on a blank search, the child with its root's name. Found while verifying: SEARCH-2 (the tokenizer keeps `name.pdf` as one word).

## 2026-12-17: E2E-1 end-to-end smoke test and SOLR-1 explicit Solr schema

- [x] **E2E-1** `docker/e2e-smoke.ps1`: gets a dev token, uploads a unique PDF to `POST /api/documents/upload`, waits for the Worker, then checks Solr with the same root-join access filter as `SolrQuery` and the outbox via `psql`. Verified live on a fresh `.\docker\up.ps1` stack (postgres 19, Solr 10.1, Keycloak 26.8.3) with migrations applied and API + Worker running: upload 200, bundle with 2 sheets, Solr returns 2 sheets for devuser's tokens and 0 for `user_e2e-unrelated-<guid>`, 0 unprocessed outbox messages. The first run failed: schemaless Solr guessed `root_id` as `text_general`, so the `{!join from=id to=root_id}` filter never matched.
- [x] **SOLR-1** `SolrSchema.RequiredFields` (`doc_type`/`root_id`/`source_file_id` string, `is_root` boolean, `sequence_number`/`source_index` pint, `name` text_general, `allowed_access_tokens` multi-valued string) and `SolrSchemaInitializer` (`ISearchSchemaInitializer`): reads `schema/fields`, adds missing fields with `add-field`, throws if a field exists with another definition. The Worker ensures the schema once before dispatching any batch and retries each poll on failure. Verified live (fields added on Worker start, then the smoke test passed). Tests: `SolrSchemaTests`, `SolrSchemaInitializerTests`, `WorkerTests.ExecuteAsync_SchemaReady_DispatchesOutboxBatch`, `ExecuteAsync_SchemaFails_DoesNotDispatch`. Sharding/routing by `root_id` not done (single core).

## 2026-12-16: AUTH-1 JWT bearer authentication

- [x] **AUTH-1** JWT bearer authentication in `Scrinium.API` via `AddScriniumJwtAuthentication` (`src/Scrinium.API/Authentication/`): `Authority`/`Audience` bound from `Authentication:Jwt` and validated on start (dev values in `appsettings.Development.json`), `RequireHttpsMetadata` false in Development only, `MapInboundClaims = false` so `sub`/`role`/`department` keep their JWT names (array claims become one claim per element; name = `preferred_username`, roles = `role`). `POST /api/documents/upload` requires authentication: 401 without a valid token, 403 if the token yields no access tokens. Verified live with the user against `.\docker\up.ps1`: no token -> 401; `get-dev-token.ps1` token -> 200 and Acls rows `user_<sub>`, `role_user`, `role_document:read`, `role_document:write`, `dept_engineering`. Real devuser token: `aud` is a single string, `role`/`department` are arrays, no default realm roles. Tests (new `tests/Scrinium.API.Tests`: WebApplicationFactory, SQLite, RS256 test key in a static `OpenIdConnectConfiguration`): `DocumentUploadAuthenticationTests` (no token, valid token + ACL rows, unknown key, wrong audience, expired, no identity claims -> 403), `JwtAuthenticationSetupTests`.
- Fixed while verifying: `SeaweedFSStorageService.PutBlobAsync` disposed the caller's stream (the request's `StreamContent` was disposed with the request), so every real upload failed with a 500 when ingestion rewound the stream. The content is now detached before the request is disposed. Tests: `SeaweedFSStorageServiceTests.PutBlobAsync_CallerStream_IsLeftOpen`, `UploadBlobAsync_CallerStream_IsLeftOpen` (both failed before the fix).

## 2026-12-16: DB-1 migrations and ISSUE-7 unique sheet positions

- [x] **DB-1** Initial EF Core migration `InitialCreate` in `src/Scrinium.Infrastructure/Persistence/Migrations`, plus design-time `ScriniumDbContextFactory` (Npgsql, no connection string; `database update` takes `--connection`). Verified: `dotnet dotnet-ef database update` on a fresh `.\docker\up.ps1` database created `Acls`, `OutboxMessages`, `Sheets`, `SourceFiles`, `Tags`, `Users`, `__EFMigrationsHistory` and the unique index. Tests: `ScriniumDbContextMigrationTests.HasPendingModelChanges_CurrentModel_ReturnsFalse` (failed before the migration existed), `GetMigrations_CurrentAssembly_ContainsAtLeastOneMigration`.
- [x] **ISSUE-7** Unique index on Sheets (`ParentSheetId`, `SequenceNumber`) in the model and the `InitialCreate` migration (roots don't collide: NULLs are distinct). `SheetHierarchyService.PromoteAsync` closes the gap lowest position first, one save per sheet, so the per-row unique check never sees a duplicate. Tests: `SheetRepositoryTests.AddAsync_DuplicatePositionInBundle_IsRejectedByUniqueIndex`, `AddAsync_SamePositionInDifferentBundles_IsAllowed`, `SheetHierarchyServiceTests.PromoteAsync_FirstOfManyChildren_ShiftsEverySiblingWithoutDuplicatePositions` (fails if the order is reversed; checked). Concurrent appends now fail instead of duplicating: follow-up ISSUE-9.

## 2026-12-16: Page viewing copy and viewer decision

- Third rendition `RenditionKind.Page`: each page is also stored as a single-page PDF (key `<sourceFileId>-<index>-page`, `application/pdf`), produced by the splitter (`PageRenditions.OpenPageAsync`) and uploaded at ingestion. Tests: `RenditionKeysTests`, `DocumentIngestionIntegrationTests.IngestDocumentAsync_NewBundle_PreRendersEveryPageUnderItsRenditionKey`.
- Decided with the user: the viewer is a bundled pdf.js in `Avalonia.Controls.WebView` (MIT since Avalonia 11.4/12; no paid Accelerate components) on Windows and Linux, and the browser for WASM. Bundles are flipped through page by page; assembly joins page renditions.

## 2026-12-16: DOC-1..DOC-5 sheets, bundles and source files

Terms agreed with the user: every page is a **Sheet**; a **root sheet** (`ParentSheetId` NULL, `SequenceNumber` 0) plus the **child sheets** that point at it (1..n) form a **bundle**, which is not a row of its own. This replaced the earlier target of a separate bundle row with no page.
- [x] **DOC-1** `Sheet` (CreateRoot/CreateChild/Promote/Demote/MoveTo) and `SourceFile` (CreateOriginal/CreateConversion), `RenditionKeys`. Tests: `SheetTests`, `SourceFileTests`, `RenditionKeysTests`.
- [x] **DOC-2** EF mapping for `Sheets` and `SourceFiles` (self-FKs, restrict deletes); `SheetRepository`, `SourceFileRepository`, `AclRepository.RemoveAllAsync`. Tests: `SheetRepositoryTests`, `SourceFileRepositoryTests` (SQLite).
- [x] **DOC-3** `DocumentIngestionService`: upload stored once (SHA-256 de-duplication), page 0 = root, renditions pre-rendered under deterministic keys (`IStorageService.PutBlobAsync`), ACL rows on the root only, rollback deletes uploaded blobs. `SheetHierarchyService` promote/demote. Tests: `DocumentIngestionIntegrationTests`, `SheetHierarchyServiceTests`, `SeaweedFSStorageServiceTests`.
- [x] **DOC-4** One Solr document per sheet with only its own fields; `root_id` on all, `allowed_access_tokens` on roots only; search filter `{!join from=id to=root_id}`. Only `SheetIndexed`/`SheetRemoved` messages remain. Tests: `SolrSearchServiceTests`, `SolrQueryTests`, `SheetIndexingHandlerTests`.
- [x] **DOC-5** Removed `Bundle`, `Document`, `IRepository`/`IBundleRepository`, `BundleRepository`, `DocumentRepository`, `BundleIndexingHandler`, `BundleIndexed`, unmapped `BundleEndpoints`. Ingestion now takes the content type. Upload with a child sheet id as `bundleId` maps to 400 (the service's `ArgumentException` is tested in `IngestDocumentAsync_BundleIdIsAChildSheet_ThrowsArgumentException`; the endpoint mapping itself is untested until TEST-1).
- Decisions (in ARCHITECTURE.md): ACLs on root sheets only (a user sees a whole bundle or none of it); sheets point into stored source files instead of per-page copies; files without fixed pages get a stored PDF conversion; renditions keyed by page, pre-rendered.

## 2026-12-16: DEV-1 rootless Podman machine

- Podman machine switched to rootless (user-mode networking also on). Verified from Windows: `get-dev-token.ps1` returns a token (`iss` = `http://localhost:8180/realms/scrinium`, with `sub`/`role`/`department`/`aud`), Solr ping OK, SeaweedFS filer PUT/GET/DELETE, Postgres 5432, pgAdmin, Keycloak admin and SeaweedFS master all reachable.

## 2026-12-16: Roadmap IDs and task specs

- Every PLAN.md item has an ID (DEV-, DOC-, DB-, AUTH-, E2E-, SEARCH-, ...). "implement <ID>" follows `docs/tasks/<ID>.md`, or drafts that spec and stops for review.
- Single document table split into DOC-1..DOC-5 (domain, EF + repository, ingestion + hierarchy, Worker + Solr, remove old types), all before DB-1. `docs/tasks/DOC-1.md` written.

## 2026-12-16: Docs aligned for agents

- `docs/ARCHITECTURE.md`: glossary (incl. principal token vs JWT access token), request-flow diagram, decisions with reasons (SeaweedFS, Solr, outbox, single document table, Keycloak), architectural decisions moved here from PLAN.md.
- Decided: INGESTION.md's single document table (Bundle = `BundleId` NULL, promotion/demotion) is the target; the code's separate tables will be refactored before the first migration. INGESTION.md §4 marked as target design.
- PLAN.md: non-goals (Elsa until "Later", no mobile clients) and "Done when" lines on the top roadmap items.
- AGENTS.md: "Copy these files" table; corrected the false `Class1.cs` build-failure claim.
- README rewritten to match the repo; `docs/TASK_TEMPLATE.md` for handing agents tasks.

## 2026-12-16: Local dev stack

- Local dev stack (`docker-compose.yml` + `docker/`): Postgres 17, pgAdmin 8.14 (preconfigured, no login), Solr 9.7 (`scrinium` core), SeaweedFS 3.80, Keycloak 26.0.7 (realm imported). Works with Podman or Docker. `.\docker\up.ps1` creates `.env` from `.env.example`, waits for health checks, and sets API/Worker user-secrets. Verified on Podman 6.2: all services healthy; pgAdmin logs in to Postgres without a prompt; SeaweedFS PUT/GET/DELETE; Solr index + token-filtered query + delete; Keycloak tokens carry `sub`/`role`/`department`/`aud` (checked from inside the container network).
- Keycloak dev realm `scrinium`: roles, groups (as `department`), users `devuser`/`devadmin`, clients `scrinium-api` (audience), `scrinium-dev` (password grant for scripts), `scrinium-desktop` (PKCE). `docker/get-dev-token.ps1` prints a token and its claims.
- AGENTS.md: narrow exception allowing obvious dev-only defaults in `.env.example`, `docker/` and the dev realm.
- Agent memory: PLAN.md restructured around a "Current focus" block; history and architecture moved to `docs/`.

## 2026-12-16: Agent rules and hooks

- AGENTS.md: project purpose, finishing sequence, enforced-style list, common build errors table, no string-built JSON/URLs, verified-only plan tracking.
- `.clinerules`: `04-editor-rules.md` merged into `01-tools.md` (one edit-failure ladder); PreToolUse hook blocks analyzer suppressions, unapproved packages, and shell file writes.

## 2026-12-16: Review-and-fix pass

A review found that earlier "done" items for search security, Docker Compose and DocumentGenerator were not actually working. Fixed and covered by 112 unit/integration tests (build 0 warnings, tests pass, `dotnet format` clean):

- **Outbox:** shared `OutboxMessageTypes` (producer/handler mismatch meant nothing was ever indexed), serializer-built payloads (`OutboxPayload`), `OutboxDispatcher` with per-message retry count (`MaxAttempts` = 5); unknown types no longer block the queue; Worker resolves handlers per scope.
- **Solr:** base URL must point at a core (`.../solr/scrinium/`); escaped queries (injection fix), `doc_type` + `allowed_access_tokens` filters, valid JSON update/delete bodies, bundle search parsing fixed.
- **Ingestion:** caller tokens become ACL rows for the bundle and its sheets; empty tokens rejected; appending requires access to the bundle; sequence numbers continue within a bundle; correct blob content types (upload crash fix); orphaned-blob cleanup on failure; long names truncated.
- **Upload endpoint** (`POST /api/documents/upload`): size, MIME type and file-signature validation (`UploadValidator`), 51 MB request size limit, `bundleId` optional (omitted = new bundle; unknown = 404; no access = 403); claims -> tokens via `AccessTokens` (`user_`, `role_`, `dept_`).
- **DocumentGenerator:** compiles, is in the solution, reads `ConnectionStrings__DefaultConnection` from the environment.
- **Tooling:** Swashbuckle 7.2.0 -> 10.3.1 (Microsoft.OpenApi 2.x); `Microsoft.EntityFrameworkCore.Sqlite` approved for `Scrinium.Ingestion.Tests`; removed `Class1.cs`/`UnitTest1.cs` leftovers and the empty `GlobalSuppressions.cs`; renamed `agents.md` -> `AGENTS.md`.
- **Configuration:** non-secret URLs in `appsettings.json` (`Storage:SeaweedFS:BaseUrl`, `Search:Solr:BaseUrl`); the connection string comes from user-secrets or the `ConnectionStrings__DefaultConnection` env var.

## Earlier

- Core domain: Identity value object, Bundle, Sheet, Tag models, repository interfaces.
- Infrastructure: EF Core DbContext (PostgreSQL), Bundle/Sheet/ACL repositories, SeaweedFS storage service, Solr search service, transactional outbox + background worker.
- API: document upload workflow (API -> SeaweedFS -> DB); codebase reformatted to `.editorconfig` (no `var`).
