# Scrinium Ingestion Rules

This document defines the mandatory workflow for any file entering the **Scrinium** system via the API.

> **Changing (architecture review, 2026-12-20):** these rules describe what is built today. Decided changes will replace parts of them as their PLAN.md items land: staged asynchronous ingestion with processing workers (ARCH-3, replaces the single upload transaction) permission levels and containers (SEC-1, SEC-2), S3 storage and resumable uploads up to about 2 GB (STOR-1, STOR-3, replaces the 50 MB limit), and previews rendered on request (RENDER-1). Details: `docs/ARCHITECTURE.md` "Decided changes". Update this file in the same change as each item. Terms (sheet, bundle, position, source file) are defined in the glossary in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## 1. Entry Point
- **Mode:** API-driven (Option C).
- **Payload:** A file upload request via REST, optionally naming an existing bundle (its bundle id) to append to.

## 2. Validation
- **MIME Type Validation:** Only `application/pdf`, `image/jpeg`, `image/png`, and `image/tiff` are accepted today. DOC, DOCX, RTF, ODT, TXT, XLS, XLSX, ODS, PPT, PPTX and ODP are planned (PLAN.md CONV-1, converted to PDF by Gotenberg); XPS/OXPS maybe later (LATER-5).
- **Size Constraint:** Files must not exceed the configured maximum size (default: 50MB).
- **Access:** The caller must have at least one principal token. Appending to an existing bundle requires one of the caller's tokens to be on that bundle's ACL.

## 3. Source Files
The uploaded file is stored **once**, unchanged, as a **source file**. Pages are never cut out into files of their own.
- **Record:** Each stored file gets a `SourceFiles` row: `BlobKey`, `FileName`, `ContentType`, `SizeBytes`, `ContentHash` (lowercase hex SHA-256), `PageCount`, and `ConvertedFromId`.
- **Formats with pages** (PDF, TIFF, JPEG, PNG): sheets point straight at the original upload. `PageCount` is its number of pages or frames.
- **Formats without fixed pages** (DOCX, XLSX; planned): the original is kept (`PageCount` is `NULL`) so users can get the original format back, and a PDF conversion is stored as a second `SourceFiles` row whose `ConvertedFromId` points at the original. Sheets point at the conversion.
- **Identical uploads** (same `ContentHash`, original uploads only) are stored once: the existing source file and its renditions are reused.
- **Lifetime:** a source file's blob may only be deleted once no sheet points at it (enforced by a foreign key; delete flow is ISSUE-3).

### 3.1 File metadata
A new source file's embedded metadata (title, author, dates, producing application, and any other key/value pairs the format holds) is extracted once and stored in the upload's transaction.
- **Storage:** `SourceFileMetadata` rows (`SourceFileId`, `Ordinal`, `Key`, `Value`), keyed by (`SourceFileId`, `Ordinal`) so a key may repeat; deleted with the source file. Metadata belongs to the source file and never changes. A re-upload of the same content reuses the stored file and its metadata (no extraction). For a PDF conversion the rows are stored on the **original**; `ISourceFileRepository.GetMetadataAsync` follows `ConvertedFromId`.
- **Extractor:** `IFileMetadataExtractor` (separate from the splitter). `MockFileMetadataExtractor` returns synthetic pairs (`title` = file name without extension, `author`, two `keyword`s, `created` = `2026-01-01T00:00:00Z`, `creator_app`, `synthetic=true`) until the real extractor (Apache Tika, ING-5). If the extractor fails (other than cancellation), a warning is logged and the file is stored without metadata; the upload still succeeds.
- **Well-known keys** (`FileMetadataKeys`): `title`, `author`, `subject`, `keyword` (repeatable), `created`, `modified`, `creator_app`. Dates are ISO 8601 UTC strings (`yyyy-MM-ddTHH:mm:ssZ`). Any other key is free (e.g. `producer`, `tiff.software`).
- **Key rules** (`MetadataKey`): lowercase; whitespace becomes `_`; only `a-z`, `0-9`, `_`, `.`, `-` are kept; leading characters that aren't a letter or digit are removed; cut to 64 characters. A key that normalizes to nothing is dropped. `=` can never be in a key.
- **Policy** (`FileMetadataPolicy.Apply`, always run on the extractor's output): applies the key rules; **drops location data** (any dot-separated part of the key starting with `gps`, or equal to `location`, `latitude`, `longitude` or `altitude`); trims values and drops empty ones; cuts values to 1,000 characters; keeps at most 200 pairs per file in their original order (the rest are dropped with a warning).

## 4. Pages, Sheets and Bundles
- **One sheet per page:** every page or frame of a source file becomes one row in the `Sheets` table, holding `SourceFileId` and `SourceIndex` (the 0-based page or frame index in that file), its `BundleId` and its `Position` in that bundle.
- **Bundle:** a row in the `Bundles` table with a stable id (UUIDv7) that never changes while sheets move in and out. Every sheet belongs to exactly one bundle; a bundle has at least one sheet, and one left without sheets is deleted. Bundles have no names (the file name is only source-file metadata, `SourceFiles.FileName`).
- **Position:** a sheet's place in its bundle, unique per bundle and **sparse** (`SheetPositions`): the first sheet gets `SheetPositions.First`, each appended sheet the bundle's last position plus `SheetPositions.Step`, so a sheet can later be placed between two others without moving either. Page 1 is the sheet with the lowest position; no sheet is special.
- **Document number:** every bundle carries a `DocumentNumber` (`Bundles.DocumentNumber`), a sequential number people can say out loud ("document 10423"), unique across bundles. Numbers come from the PostgreSQL sequence `DocumentNumbers` (through `IDocumentNumberAllocator`); gaps are allowed (a rolled-back upload uses one up) and a number is never reused.
- **Upload facts:** every sheet records `UploadedAt` (when the page entered Scrinium as this sheet; one timestamp per upload) and `UploadedBy` (the uploader's subject claim, `sub`). They live on the sheet, not the source file, because a re-upload of the same content by someone else reuses the source file but makes new sheets. Promotion and moves keep them. Sheets stored before DOC-2 have neither.
- **New upload:** a new bundle with the next document number; its pages become its sheets in page order, at positions `First`, `First + Step`, ...
- **Append to a bundle:** every page (from page 0) becomes a sheet of that bundle, positioned after its last sheet. The bundle keeps its document number.
- **One writer per bundle at a time:** an upload, promotion or move that adds a sheet to a bundle locks the bundle's row first (`IBundleRepository.LockAsync`), so two writers can't take the same position.
- **Promotion:** a sheet moves out of its bundle (which must keep at least one other sheet) into a new bundle of its own with a new document number. No other sheet moves; its old bundle's later sheets keep their positions.
- **Move:** a sheet goes to the end of another bundle. Its old bundle keeps its document number unless the move left it empty: then the bundle is deleted with its ACL rows and its number is retired (never handed out again).
- **Re-assembly ("Virtual Assembly"):** a bundle's PDF is generated on the fly by joining, for each sheet in `Position` order, the viewing copy (§5) of page `SourceIndex` of its source file.

## 5. Renditions
For every page of a newly stored source file, three renditions are pre-rendered and stored in **SeaweedFS**:
- **Thumbnail:** small, highly compressed image for grid/list views.
- **Preview:** medium-resolution image for quick side-panel viewing.
- **Page (viewing copy):** the page as a **single-page PDF**, shown by the viewer. For a PDF source it is that page cut out (vector, keeps the text layer, sharp at any zoom). For an image frame (TIFF, JPEG, PNG) it is the image wrapped in a one-page PDF without quality loss (JPEG embedded as-is, others losslessly compressed). The viewer therefore only ever handles PDF.

Renditions belong to a page of a source file, not to a sheet: their blob keys are derived from (`SourceFileId`, `SourceIndex`, kind) by `RenditionKeys.For`, so moving, promoting or reordering sheets never touches them, and identical uploads share them. They are a cache: a missing one can be rendered again from the source file, which stays the original.

**Viewing a bundle:** the client gets the bundle's sheets in `Position` order and loads each sheet's page rendition as the user flips to it, prefetching the next few. No whole-bundle PDF is built just to view it.

## 6. Access Control
- **ACL rows belong to the bundle** (`Acls.ResourceId` is the bundle id). Sheets have no ACL rows; a sheet's access is always its bundle's. A user sees a whole bundle or none of it.
- **New bundle:** the caller's tokens become the bundle's ACL rows.
- **Promotion:** the new bundle gets a copy of the old bundle's ACL rows, so nobody's access changes.
- **Move:** the target bundle's ACL applies to the moved sheet from then on. The caller needs access to both bundles.

## 7. Intelligence Pipeline
Each individual sheet undergoes an asynchronous processing pipeline (planned):
1. **OCR:** Extract text from the page.
2. **Metadata Extraction:** Identify **Date**, **Correspondent**, and **Document Type**.
3. **Inheritance:** Sheets inherit bundle-level metadata from their bundle unless unique/conflicting data is found on the sheet.
4. **Tagging:** Automatically apply tags based on extracted entities.

## 8. Persistence & Synchronization
Data must be saved following the **Single Source of Truth** principle:
1. **Storage:** Source files and renditions are stored in **SeaweedFS**.
2. **Relational Storage:** Source files, page texts, sheets, hierarchy, ACLs and tags are stored in **PostgreSQL** (ensuring ACID compliance), in one transaction per upload. A page's extracted text lives in `PageTexts`, keyed by the page (`SourceFileId`, `SourceIndex`) like renditions, never by sheet: moving, promoting or reordering a sheet leaves it alone, and a re-upload of the same file reuses it. No row means the text was not extracted yet; an empty `Text` means the page has none. Until OCR (ING-3) the mock splitter writes synthetic text that includes the file name.
3. **Search Projection:** Upon successful PostgreSQL commit, the change is synchronized to **Apache Solr** via the **Transactional Outbox pattern**: one `SheetIndexed` message per sheet that was added or moved (its payload names the bundle whose document may still hold the sheet, so a moved sheet's old document is deleted), `SheetRemoved` for a removed sheet, and `BundleIndexed` for a bundle that was created or whose ACL or number changed.
4. **Search documents:** one Solr document per sheet and one per bundle, told apart by `doc_type` (`sheet`/`bundle`). Ids are `bundleId!sheetId` and `bundleId!bundle` (`SolrDocumentIds`), so SolrCloud's compositeId router keeps a bundle's documents on one shard. A bundle document (`SolrBundleDocument.From`) holds `bundle_id`, `doc_number`, `created_at` and the ACL tokens in `allowed_access_tokens`. A sheet document (`SolrSheetDocument.From`, fed a `SheetIndexEntry` by the Worker's `SearchIndexConsumer`, which writes each outbox batch in one Solr update with `commitWithin=1000`): the sheet's own fields (`id`, `sheet_id`, `bundle_id`, `position`, `source_file_id`, `source_index`), the bundle's `doc_number` on **every** sheet (a sheet changes bundle only by upload, promotion or move, which re-index it), its upload facts (`uploaded_at`, `uploaded_by`), and its original file's facts and metadata (a conversion's are its original's): `file_name`, `file_ext`, `content_type`, `file_size`, the well-known keys as typed fields (`file_title`, `file_author`, `file_subject`, `file_keywords`, `file_created`, `file_modified`, `file_creator_app`; dates only if they parse as ISO 8601 UTC), every pair as `key=value` in `file_meta` and every value as words in `file_meta_text`. Sheet documents carry no access tokens. `page_text` is set when the page text is known, with U+E000/U+E001 (the highlight markers) removed. Field types are explicit (`SolrSchema.RequiredFields`, added by the Worker before indexing): `doc_type`, `bundle_id`, `sheet_id`, `source_file_id`, `uploaded_by`, `file_ext`, `content_type`, `file_creator_app` are `string`; `source_index` `pint`; `position`, `doc_number`, `file_size` `plong`; `created_at`, `uploaded_at`, `file_created`, `file_modified` `pdate`; `page_text` `text_en` (English stemming); `file_name` `text_filename` (`SolrSchema.FileNameType`: split at whitespace, `.`, `_`, `-`, parentheses and brackets, lowercased, accents folded); `file_title`, `file_author`, `file_subject` `text_general`; multi-valued: `allowed_access_tokens` and `file_meta` (`string`), `file_keywords` and `file_meta_text` (`text_general`). Changing a type needs SEARCH-3's rebuild.
5. **Search query:** each word must match within one of `page_text`, `file_name`, `file_title`, `file_author`, `file_subject`, `file_keywords`, `file_meta_text` (`f1:(a AND b) OR f2:(a AND b) ...`); a query that is one whole number also matches `doc_number`. A blank query matches every sheet. Every search filters on `doc_type:sheet`. Structured filters (`documentNumber`, `contentType`, `fileName`, `author`, `createdFrom`/`createdTo`, `uploadedFrom`/`uploadedTo`, `uploadedBy`, `fileMeta=key=value`) are checked by `SearchRequestParser` (400 on a bad value) and each becomes one `fq` tagged with its name (`created`/`uploaded` for the date ranges) so future facets can exclude it. Results are **one hit per bundle**: `{!collapse tag=bundle field=bundle_id sort='score desc,position asc'}` keeps each bundle's best-matching sheet (the lowest page on a tie), the sort is `score desc,bundle_id asc`, and `total` counts bundles. Each hit carries its own `doc_number`, `file_name`, `content_type` and `uploaded_at`; a non-blank query also asks the unified highlighter for one `page_text` snippet with U+E000/U+E001 markers, which `SearchSnippet.Parse` turns into text/match parts (no snippet when the match isn't in the page text).
6. **Search filter:** text may match any sheet, but results are filtered by joining each sheet to its bundle document, the only document with tokens: `fq={!join from=bundle_id to=bundle_id}allowed_access_tokens:(<caller's tokens>)` (`SolrQuery.BuildBundleAccessFilter`, built on the generic `BuildBundleJoinFilter` so bundle tags can use it later). The join and the collapse need a bundle's documents in the same core or shard, which the `bundleId!...` ids give under compositeId routing.