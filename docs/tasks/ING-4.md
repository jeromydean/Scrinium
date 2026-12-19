# ING-4: Extract and store source-file metadata

**PLAN item:** Roadmap §3 "Ingestion & storage", ING-4. **Status:** done 2026-12-19 (see `docs/HISTORY.md`; approved by the user 2026-12-19; written 2026-12-19 from the search and metadata discussion; see "Search and metadata model" in `docs/ARCHITECTURE.md`).

**Goal:** Ingestion extracts a new source file's embedded metadata (title, author, dates, producing application, and any other key/value pairs the format holds) and stores it in PostgreSQL in the upload's transaction, so SEARCH-2 can index it. Until the real extractor exists (ING-1), a mock produces synthetic metadata.

**Decisions already made (don't revisit):**
- **Metadata belongs to the source file** and never changes after extraction (the file never changes). Sheets don't own it; a sheet reaches it through `SourceFileId`. A re-upload of the same content reuses the stored file and its metadata (extraction is skipped, like splitting). For a PDF conversion (CONV-1), metadata is stored on the **original**; readers follow `ConvertedFromId`.
- **One storage shape: key/value rows.** Table `SourceFileMetadata` (`SourceFileId`, `Ordinal`, `Key`, `Value`), key (`SourceFileId`, `Ordinal`), FK to `SourceFiles` with cascade. A key may repeat (e.g. several `keyword` rows). Chosen over a `jsonb` column and over typed columns because it works the same on PostgreSQL and SQLite, handles repeated keys natively, and has the same shape the later user-entered sheet metadata (LATER-4) will use. PostgreSQL never queries it; Solr does.
- **Well-known keys** are constants in `FileMetadataKeys` (Core): `title`, `author`, `subject`, `keyword` (repeatable), `created`, `modified`, `creator_app`. Dates are stored as ISO 8601 round-trip strings in UTC (`yyyy-MM-ddTHH:mm:ssZ`). Every other key is free (e.g. `producer`, `page_size`, `tiff.software`). SEARCH-2 maps the well-known keys to typed Solr fields and puts all pairs in the catch-all `file_meta` field.
- **Key rules** (pure logic in `MetadataKey`, Core): keys are normalized to lowercase; spaces become `_`; only `a-z`, `0-9`, `_`, `.`, `-` remain; 1 to 64 characters; must start with a letter or digit. A key that normalizes to nothing is dropped. Because `=` can never be in a key, `key=value` stays unambiguous in Solr (split at the first `=`).
- **Value rules:** trimmed; empty values dropped; at most 1,000 characters (longer values are cut, not rejected); at most 200 pairs per file (the rest are dropped and a warning is logged).
- **Location data is never stored.** `FileMetadataPolicy.Apply` (pure, Core) drops any key starting with `gps` or equal to `location`, `latitude`, `longitude`, `altitude`, and applies the key and value rules. Ingestion always runs it on the extractor's output, so a future extractor can't forget it (AGENTS.md: no PII).
- **A separate extractor interface**, not a change to `IDocumentSplitter`: `IFileMetadataExtractor.ExtractAsync(Stream fileStream, string fileName, string contentType, CancellationToken ct)` returns `IReadOnlyList<MetadataEntry>` (`MetadataEntry(string Key, string Value)`, a record in `Scrinium.Core.Models`). ING-1 can implement both interfaces with the same PDF/imaging library.
- **Mock (quick win, now):** `MockFileMetadataExtractor` in `Scrinium.Ingestion`, registered in the API and `Scrinium.DocumentGenerator`, returns, for any file:
  - `title` = the file name without its extension
  - `author` = `Synthetic Author`
  - `keyword` = `synthetic`, and `keyword` = `scrinium`
  - `created` = `2026-01-01T00:00:00Z` (fixed, so date-filter tests are stable)
  - `creator_app` = `MockFileMetadataExtractor`
  - `synthetic` = `true`
- **Extraction failure is not an upload failure:** if the extractor throws (other than for cancellation), ingestion logs a warning and stores no metadata. The upload still succeeds.

**Done when:**
- `src/Scrinium.Core/Models/MetadataEntry.cs`, `SourceFileMetadata.cs` (entity: private constructor for EF, `Create(sourceFileId, ordinal, key, value)` with guards: null id or key or value → `ArgumentNullException`; negative ordinal → `ArgumentOutOfRangeException`; a key that isn't already normalized → `ArgumentException`).
- `src/Scrinium.Core/Ingestion/FileMetadataKeys.cs`, `MetadataKey.cs` (`Normalize(string) → string?`, `IsValid(string)`), `FileMetadataPolicy.cs` (`Apply(IEnumerable<MetadataEntry>) → IReadOnlyList<MetadataEntry>`).
- `src/Scrinium.Core/Interfaces/IFileMetadataExtractor.cs`; `src/Scrinium.Ingestion/MockFileMetadataExtractor.cs`.
- `ScriniumDbContext`: `DbSet<SourceFileMetadata>`, mapping as above (`Key` max 64, `Value` max 1,000). Migration `AddSourceFileMetadata`. `HasPendingModelChanges_CurrentModel_ReturnsFalse` still passes.
- `ISourceFileRepository.AddMetadataAsync(IEnumerable<SourceFileMetadata>, ct)` and `GetMetadataAsync(Identity sourceFileId, ct)` (ordered by `Ordinal`; for a conversion, the original's rows).
- `DocumentIngestionService` takes `IFileMetadataExtractor`; for a **newly stored** source file it extracts, applies `FileMetadataPolicy`, and saves the rows in the upload's transaction. A reused file triggers no extraction.
- Tests:
  - `MetadataKeyTests` (theory: case, spaces, invalid characters, too long, empty → `null`, leading `_` handling).
  - `FileMetadataPolicyTests`: GPS and location keys are dropped; empty values are dropped; long values are cut; the pair limit; duplicate keys are kept in order.
  - `SourceFileMetadataTests` (create, guards).
  - `MockFileMetadataExtractorTests`: the synthetic pairs.
  - `SourceFileRepositoryTests`: add and read in order; a conversion reads the original's rows.
  - `DocumentIngestionIntegrationTests`: an upload stores the policy-filtered pairs; a re-upload stores no duplicates and doesn't call the extractor (Moq `Verify`, because the call is the behavior); an extractor that throws → the upload succeeds without metadata.
- **Live check:** apply the migration to the dev database, upload through `docker/e2e-smoke.ps1`, and query `SourceFileMetadata` for the run's source file (psql through `podman exec`): the six synthetic keys are there. (Search on them is SEARCH-2.)
- `INGESTION.md` (new subsection under §3 Source Files: metadata, keys, policy) and the `docs/ARCHITECTURE.md` glossary ("File metadata") describe it.
- Definition of done in AGENTS.md passes.

**Files:** `src/Scrinium.Core/Models/` (`MetadataEntry.cs`, `SourceFileMetadata.cs`), `src/Scrinium.Core/Ingestion/` (`FileMetadataKeys.cs`, `MetadataKey.cs`, `FileMetadataPolicy.cs`), `src/Scrinium.Core/Interfaces/` (`IFileMetadataExtractor.cs`, `ISourceFileRepository.cs`); `src/Scrinium.Ingestion/MockFileMetadataExtractor.cs`; `src/Scrinium.Infrastructure/Persistence/ScriniumDbContext.cs`, `Migrations/`, `Repositories/SourceFileRepository.cs`; `src/Scrinium.Infrastructure/Services/DocumentIngestionService.cs`; `src/Scrinium.API/Program.cs`; `src/Scrinium.DocumentGenerator/Program.cs`; matching tests; `INGESTION.md`; `docs/ARCHITECTURE.md`. Copy `UploadValidator`/`UploadValidatorTests` for the pure policy classes, and `PageText` (TEXT-1) for the entity, mapping and repository method.

**Out of scope:** Solr indexing and search of metadata (SEARCH-2); a real extractor (ING-1; needs libraries); user-entered metadata (LATER-4); an API that returns metadata; DOCX/XLSX properties (CONV-1); new packages.