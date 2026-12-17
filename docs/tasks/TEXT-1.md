# TEXT-1: Page text on every sheet (stored, indexed and searchable)

**PLAN item:** Roadmap §2 "Security & search", TEXT-1. **Status:** done 2026-12-17 (reviewed by the user 2026-12-17; TEXT-2 folded in).

**Goal:** Every page of a source file can have extracted text (OCR later, ING-3). Ingestion stores it in PostgreSQL, each sheet carries its page's text, and the Worker indexes it into the sheet's Solr document as `page_text`. `GET /api/search` matches it, so a word query also finds child pages. Until real OCR exists, the mock splitter produces synthetic text, so tests and the dev stack have text to work with.

**Decisions already made (don't revisit):**
- **Text belongs to the page, not the sheet**: a new `PageTexts` table keyed by (`SourceFileId`, `SourceIndex`), like renditions (`RenditionKeys`). Moving, promoting or reordering a sheet never touches it. A re-upload of the same file reuses the stored source file and its text (ingestion skips the splitter then, as today).
- **`null` vs empty:** no row (or `Sheet.PageText == null`) means "not extracted yet"; an empty string means "extracted, the page has no text". PostgreSQL column type `text`, no length limit.
- **The splitter returns the text:** `PageRenditions` gets `string? Text` (last, optional parameter, default `null`). The real splitter (ING-1) can fill it from a PDF's text layer, and OCR (ING-3) for scans.
- **Synthetic text from `MockDocumentSplitter`:** `Synthetic page text: page <n> of <count> of <fileName>.`, with `<n>` 1-based. It includes the file name so a later search test can find one upload's pages by a unique word (TEXT-2).
- **`Sheet.PageText`** is `string?`, not stored on the `Sheets` row. `SheetRepository` loads it from `PageTexts`, the same way it loads `AllowedAccessTokens` from the ACL rows. Set it with `Sheet.SetPageText(string? text)`.
- **Solr:** new explicit field `page_text`, `text_general`, single-valued, in `SolrSchema.RequiredFields`. Every sheet (root and child) gets it when its text is not `null`. The Worker adds the missing field on start (existing `SolrSchemaInitializer`), so no core reset is needed. Documents indexed before this change simply lack the field until re-indexed.
- **Search matches `name` or `page_text`** (TEXT-2, folded in). This replaces SEARCH-1's "a word query returns root sheets only". Every word must match within one field: `name:(a AND b) OR page_text:(a AND b)`, built by a new `SolrQuery.BuildFieldsQuery(fields, userQuery)`; a blank query stays `*:*`. Words split across the two fields (one in the root's name, one in a child's text) don't match; edismax is not used. The sort (`score desc, root_id asc, sequence_number asc`), paging and response shape stay as SEARCH-1 left them; a root matching both fields simply scores higher.

**Done when:**
- `src/Scrinium.Core/Models/PageText.cs`: `sealed` entity with `SourceFileId`, `SourceIndex`, `Text`, a private parameterless constructor for EF, and `PageText.Create(sourceFileId, sourceIndex, text)`. It throws `ArgumentNullException` for a null id or text, and `ArgumentOutOfRangeException` for `sourceIndex < 0`.
- `ScriniumDbContext`: `DbSet<PageText> PageTexts`, composite key (`SourceFileId`, `SourceIndex`), FK to `SourceFiles` (cascade). New migration `AddPageTexts`; `HasPendingModelChanges_CurrentModel_ReturnsFalse` still passes.
- `DocumentIngestionService` saves one `PageText` per page whose `Text` is not `null`, in the same transaction as the source file, through a new `ISourceFileRepository.AddPageTextsAsync`.
- `SheetRepository.GetByIdAsync` (and `GetChildrenAsync`) set `Sheet.PageText` from the sheet's page.
- `SolrSearchService.IndexSheetAsync` writes `page_text` when `sheet.PageText` is not `null`; `SolrSchema.RequiredFields` has `page_text`.
- Tests:
  - `PageTextTests` (create, guards).
  - `SheetTests.SetPageText_*`.
  - `DocumentIngestionIntegrationTests`: an upload stores each page's text; a page with `null` text stores no row; a re-upload of the same file stores no duplicate rows.
  - `SheetRepositoryTests`: a loaded sheet carries its page's text, or `null` without a row.
  - `SolrSearchServiceTests`: root and child post `page_text`; a sheet without text has no `page_text`.
  - `SolrSchemaTests` updated.
  - `SolrQueryTests.BuildFieldsQuery_*`: the escaped per-field conjunction joined by `OR`; blank → `*:*`; no fields → `ArgumentException`.
  - `SolrSearchServiceTests`: the query covers `name` and `page_text`.
  - `MockDocumentSplitterTests` (or the nearest existing test): the synthetic text per page.
- **Live check:** apply the migration to the dev database, and run the smoke test. `docker/e2e-smoke.ps1` also checks that each of the bundle's Solr documents has a `page_text` containing the uploaded file name, and `GET /api/search?q=<run id>` now returns every sheet of the bundle (`total` = the sheet count), the root plus each child carrying the root's `rootName`.
- `INGESTION.md` §8 (search documents) and the glossary in `docs/ARCHITECTURE.md` describe `PageTexts` and `page_text`.
- Definition of done in AGENTS.md passes.

**Files:** `src/Scrinium.Core/Models/PageText.cs` (new), `Sheet.cs`, `src/Scrinium.Core/Interfaces/PageRenditions.cs`, `ISourceFileRepository.cs`; `src/Scrinium.Ingestion/MockDocumentSplitter.cs`; `src/Scrinium.Infrastructure/Persistence/ScriniumDbContext.cs`, `Migrations/` (generated), `Repositories/SourceFileRepository.cs`, `SheetRepository.cs`; `src/Scrinium.Infrastructure/Services/DocumentIngestionService.cs`; `src/Scrinium.Infrastructure/Search/Solr/SolrSchema.cs`, `SolrSearchService.cs`, `SolrQuery.cs`; matching tests; `docker/e2e-smoke.ps1`; `INGESTION.md` §8; `docs/ARCHITECTURE.md` glossary. Copy the repository/test shape of `OutboxRepository` / `OutboxRepositoryTests` and the workflow test shape of `DocumentIngestionIntegrationTests`.

**Out of scope:** edismax or cross-field matching; real OCR or PDF text extraction (ING-1, ING-3); re-indexing existing documents; highlighting; returning text from any API; names on child sheets; SEARCH-2's tokenizer; new packages.
