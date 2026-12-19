# Scrinium Ingestion Rules

This document defines the mandatory workflow for any file entering the **Scrinium** system via the API. Terms (sheet, root sheet, bundle, source file) are defined in the glossary in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## 1. Entry Point
- **Mode:** API-driven (Option C).
- **Payload:** A file upload request via REST, optionally naming an existing bundle (its root sheet id) to append to.

## 2. Validation
- **MIME Type Validation:** Only `application/pdf`, `image/jpeg`, `image/png`, and `image/tiff` are accepted today. DOC, DOCX, RTF, ODT, TXT, XLS, XLSX, ODS, PPT, PPTX and ODP are planned (PLAN.md CONV-1, converted to PDF by Gotenberg); XPS/OXPS maybe later (LATER-5).
- **Size Constraint:** Files must not exceed the configured maximum size (default: 50MB).
- **Access:** The caller must have at least one principal token. Appending to an existing bundle requires one of the caller's tokens to be on that bundle's root sheet.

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
- **Extractor:** `IFileMetadataExtractor` (separate from the splitter). `MockFileMetadataExtractor` returns synthetic pairs (`title` = file name without extension, `author`, two `keyword`s, `created` = `2026-01-01T00:00:00Z`, `creator_app`, `synthetic=true`) until the real extractor (ING-1). If the extractor fails (other than cancellation), a warning is logged and the file is stored without metadata; the upload still succeeds.
- **Well-known keys** (`FileMetadataKeys`): `title`, `author`, `subject`, `keyword` (repeatable), `created`, `modified`, `creator_app`. Dates are ISO 8601 UTC strings (`yyyy-MM-ddTHH:mm:ssZ`). Any other key is free (e.g. `producer`, `tiff.software`).
- **Key rules** (`MetadataKey`): lowercase; whitespace becomes `_`; only `a-z`, `0-9`, `_`, `.`, `-` are kept; leading characters that aren't a letter or digit are removed; cut to 64 characters. A key that normalizes to nothing is dropped. `=` can never be in a key.
- **Policy** (`FileMetadataPolicy.Apply`, always run on the extractor's output): applies the key rules; **drops location data** (any dot-separated part of the key starting with `gps`, or equal to `location`, `latitude`, `longitude` or `altitude`); trims values and drops empty ones; cuts values to 1,000 characters; keeps at most 200 pairs per file in their original order (the rest are dropped with a warning).

## 4. Pages, Sheets and Bundles
- **One sheet per page:** every page or frame of a source file becomes one row in the flat `Sheets` table, holding `SourceFileId` and `SourceIndex` (the 0-based page or frame index in that file).
- **Root sheet:** `ParentSheetId` is `NULL` and `SequenceNumber` is `0`. A root sheet starts a **bundle**.
- **Child sheet:** `ParentSheetId` is the id of a root sheet; `SequenceNumber` is its position in the bundle, from `1`.
- **Bundle:** a root sheet plus every sheet that points at it. A root sheet with no children is a one-page bundle. A bundle is not a row of its own: it is identified by its root sheet's id. Bundles have no names (the file name is only source-file metadata, `SourceFiles.FileName`).
- **Document number:** only root sheets carry a `DocumentNumber`, a sequential number people can say out loud ("document 10423"), unique across bundles. Numbers come from the PostgreSQL sequence `DocumentNumbers` (through `IDocumentNumberAllocator`); gaps are allowed (a rolled-back upload uses one up) and a number is never reused.
- **Upload facts:** every sheet records `UploadedAt` (when the page entered Scrinium as this sheet; one timestamp per upload) and `UploadedBy` (the uploader's subject claim, `sub`). They live on the sheet, not the source file, because a re-upload of the same content by someone else reuses the source file but makes new sheets. Promotion, demotion and moves keep them. Sheets stored before DOC-2 have neither.
- **New upload:** page 0 becomes the root sheet with the next document number, and pages 1..n become its children with sequence numbers 1..n.
- **Append to a bundle:** every page (from page 0) becomes a child, numbered after the bundle's last child. The bundle keeps its document number.
- **No deep nesting:** a child's parent is always a root. Hierarchies are strictly one level deep.
- **Promotion:** a child becomes a root by clearing its `ParentSheetId` (sequence number 0) and gets a new document number: it starts a new bundle. Its old bundle's later sheets move up one position.
- **Demotion:** a root becomes the last child of another bundle and its document number is retired (cleared, never handed out again). A root that still has children cannot be demoted.
- **Re-assembly ("Virtual Assembly"):** a bundle's PDF is generated on the fly by joining, for the root sheet and then each child in `SequenceNumber` order, the viewing copy (§5) of page `SourceIndex` of its source file.

## 5. Renditions
For every page of a newly stored source file, three renditions are pre-rendered and stored in **SeaweedFS**:
- **Thumbnail:** small, highly compressed image for grid/list views.
- **Preview:** medium-resolution image for quick side-panel viewing.
- **Page (viewing copy):** the page as a **single-page PDF**, shown by the viewer. For a PDF source it is that page cut out (vector, keeps the text layer, sharp at any zoom). For an image frame (TIFF, JPEG, PNG) it is the image wrapped in a one-page PDF without quality loss (JPEG embedded as-is, others losslessly compressed). The viewer therefore only ever handles PDF.

Renditions belong to a page of a source file, not to a sheet: their blob keys are derived from (`SourceFileId`, `SourceIndex`, kind) by `RenditionKeys.For`, so moving, promoting or reordering sheets never touches them, and identical uploads share them. They are a cache: a missing one can be rendered again from the source file, which stays the original.

**Viewing a bundle:** the client gets the bundle's sheets in order (root, then children by `SequenceNumber`) and loads each sheet's page rendition as the user flips to it, prefetching the next few. No whole-bundle PDF is built just to view it.

## 6. Access Control
- **ACL rows live on root sheets only.** A child sheet has no ACL rows; its access is always its root's. A user sees a whole bundle or none of it.
- **New bundle:** the caller's tokens become the root sheet's ACL rows.
- **Promotion:** the new root gets a copy of its old root's ACL rows, so nobody's access changes.
- **Demotion:** the sheet's own ACL rows are deleted and its new root's ACL applies. The caller needs access to both bundles.

## 7. Intelligence Pipeline
Each individual sheet undergoes an asynchronous processing pipeline (planned):
1. **OCR:** Extract text from the page.
2. **Metadata Extraction:** Identify **Date**, **Correspondent**, and **Document Type**.
3. **Inheritance:** Child sheets inherit metadata from their root sheet unless unique/conflicting data is found on the sheet.
4. **Tagging:** Automatically apply tags based on extracted entities.

## 8. Persistence & Synchronization
Data must be saved following the **Single Source of Truth** principle:
1. **Storage:** Source files and renditions are stored in **SeaweedFS**.
2. **Relational Storage:** Source files, page texts, sheets, hierarchy, ACLs and tags are stored in **PostgreSQL** (ensuring ACID compliance), in one transaction per upload. A page's extracted text lives in `PageTexts`, keyed by the page (`SourceFileId`, `SourceIndex`) like renditions, never by sheet: moving, promoting or reordering a sheet leaves it alone, and a re-upload of the same file reuses it. No row means the text was not extracted yet; an empty `Text` means the page has none. Until OCR (ING-3) the mock splitter writes synthetic text that includes the file name.
3. **Search Projection:** Upon successful PostgreSQL commit, the change is synchronized to **Apache Solr** via the **Transactional Outbox pattern**: one `SheetIndexed` message per sheet that was added, moved, or whose root's ACL changed.
4. **Search documents:** one Solr document per sheet with only that sheet's fields (`id`, `root_id`, `is_root`, `sequence_number`, `source_file_id`, `source_index`). `root_id` is the root's id (a root's own id for a root). Only root sheets also carry `doc_number` and `allowed_access_tokens` (children don't carry the number yet; SEARCH-2 copies it onto every sheet). Upload facts are not indexed yet (SEARCH-2). Every sheet whose page text is known (root or child) carries it as `page_text`; a sheet without a `PageTexts` row has no `page_text` (documents indexed before TEXT-1 lack it until re-indexed). Field types are explicit (`SolrSchema.RequiredFields`, added by the Worker before indexing): `doc_type`, `root_id` and `source_file_id` are `string`, `is_root` is `boolean`, `sequence_number` and `source_index` are `pint`, `doc_number` is `plong`, `page_text` is single-valued `text_general`, and `allowed_access_tokens` is a multi-valued `string`.
5. **Search query:** a word query matches any sheet's `page_text`, and every word must match (`page_text:(a AND b)`). A blank query matches every sheet. Each hit carries its bundle's document number: a root's own `doc_number`, and for children one lookup of their roots per page of results. Cores made before DOC-2 still have a `name` field; nothing writes or reads it, and SEARCH-3's rebuild deletes it.
6. **Search filter:** text may match any sheet, but results are filtered by joining each sheet to its root: `fq={!join from=id to=root_id}allowed_access_tokens:(<caller's tokens>)`. A Solr join needs a root and its children in the same core or shard, so a sharded setup must route documents by `root_id`.