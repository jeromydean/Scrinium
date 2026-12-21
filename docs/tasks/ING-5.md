# ING-5: File metadata and text-layer extraction with Apache Tika

**PLAN item:** Roadmap §0 "Ingestion intelligence", ING-5 (reprioritized with the user 2026-12-21); decision row "Apache Tika for metadata and text extraction" in `docs/ARCHITECTURE.md`. Needs ARCH-3 (done) and CONV-1 (done). ING-3 (OCR) builds on it. **Status:** approved 2026-12-21 (the user accepted every recommendation in "Review questions"). **ING-5a done 2026-12-21**; the spike's corrections are written into this spec (marked *spike:*). **ING-5b done 2026-12-21**; ING-5 is finished.

**Goal:** Every upload's original is read by Apache Tika. Its real metadata (title, author, dates, creating application, EXIF, …) replaces the synthetic metadata of `MockFileMetadataExtractor`. Every page with a text layer gets that text in `PageTexts`, so search finds it and shows snippets. Pages without a text layer (scans, photos) get an empty text, which ING-3 will OCR.

**Why it is split:** about 15 files. One design built in two steps, one conversation each unless the user says otherwise. Each step ends with the Definition of done.
- **ING-5a: spike, Tika and its client.** Measure Tika (and, for PDFs, Gotenberg's ExifTool route) on real sample files. Add the `tika-server` container to the dev stack. Add a typed client that returns the metadata and the page texts, the pure key mapper, and `FileMetadataPolicy`'s `geo` rule. Add container tests against the real Tika. Nothing in the pipeline calls the client yet.
- **ING-5b: the pipeline.** The Extract stage stores page texts as well as metadata. Register the Tika client in place of the mock. Update the docs. Add a UI live check that finds a fresh upload by a word on its second page.

## Decisions already made (don't revisit)

- **Extractor: Apache Tika** (the user, 2026-12-20). It runs as the `tika-server` container (Apache 2.0) and is called over plain HTTP with a typed `HttpClient`. No .NET package. Pin the image like the other containers; **the user picks the tag** before it is pulled (as for Gotenberg, CONV-1a). Add its notices to `third-party/`.
- **OCR is ING-3**, with Tesseract from the Tika image variant that includes it. ING-5 asks Tika for **no OCR**: every request sends `X-Tika-OCRskipOcr: true`, even if the image has Tesseract.
- **Runs in the processing worker**, never in the API or the Worker, like Gotenberg.
- **Metadata is read from the original** and stored on it (already true in `ExtractStage`). For an Office file that means the DOCX/XLSX/… itself, not its PDF conversion.
- **Page text is read from the file whose pages became sheets** (`PagesFile`): the PDF original, or the PDF conversion of an Office or text file. Only that PDF's pages line up with `SourceIndex`. A DOCX has no pages of its own.
- **Every extractor's output still passes through `FileMetadataPolicy`** in `ExtractStage`. The policy also drops `geo.*` (today `geo:lat` would normalize to `geolat` and slip through).
- **Resilience:** `AddScriniumResilience` with its own section `Http:Resilience:Extraction` (ARCH-3c).
- **Development phase: no data migration** (AGENTS.md). No schema change is planned. If one turns out to be needed, generate the EF migration and reset the dev stack.

## Design

### Spike (ING-5a, first)

Write the results to `docs/benchmarks/ING-5.md`, in the same shape as `docs/benchmarks/CONV-1.md`: a results table, then "What this settles". Run Tika with the flags planned for `docker-compose.yml`.

Sample files:
- The PDFs in `samples/` (real public CMS forms, git-ignored, never committed): form fields, many pages, a large file (`10050-medicare-and-you.pdf`, 3.6 MB).
- Synthetic files made by the existing helpers: `SyntheticPdf.CreateDocument` (known text per page), `SyntheticDocx`, the container tests' `SyntheticOfficeFiles` (DOCX, XLSX, PPTX, ODT, ODS, ODP, RTF, TXT, plus the password-protected ones from the CONV-1 spike).
- Images: a JPEG and a TIFF with EXIF, including GPS tags, made inside the container or by a small test helper. A PNG.
- Error cases: a truncated PDF, an encrypted PDF (with and without an owner-only password), PNG bytes sent as a PDF.

For each file, record:
1. **Metadata:** `PUT /meta` with `Accept: application/json`. Record every raw key, which keys repeat the same value (e.g. `pdf:docinfo:title` and `dc:title`), the date formats, and which keys hold PDF Subject and Keywords.
2. **Page text:** `PUT /tika` with `Accept: text/html` (XHTML). Does each PDF page come as exactly one `<div class="page">`? Where do form-field values and attachments go (`<div class="embedded">`, `<div class="annotation">`)? Does the page count match the splitter's?
3. **Status and time** for each case, including the errors (what Tika returns for a damaged or encrypted file: 422? 500? an empty 200?).
4. **Gotenberg ExifTool** (`POST /forms/pdfengines/metadata/read`), for the PDFs only, since that route reads only PDFs. Does it find anything Tika misses? The expected answer is "no, or nothing that matters". The PLAN says ExifTool "may add to" Tika. If the spike shows it adds nothing useful, ING-5 doesn't call it; if it does, stop and ask before adding a second extractor.

The spike **confirms or corrects** the mapping table, the drop list, the error mapping and the timeouts below. Write every change into this spec and the benchmark doc before ING-5a's code. If a finding contradicts a decision above, stop and ask.

### Tika container (ING-5a)

`docker-compose.yml`, next to Gotenberg:

```yaml
  tika:
    image: apache/tika:<tag chosen by the user>
    container_name: scrinium-tika
    ports:
      - "9998:9998"
    healthcheck: # GET /version answers once the server is up
```

- The tag is pinned: `apache/tika:3.4.0.0-full` (the newest 3.x `-full` at pull time, review question 1). `ContainerImages.Tika` in `tests/Scrinium.Containers.Tests` must equal it, as for Gotenberg. *Spike:* Tika 4.x images exist too (`4.3.0-full`); moving to 4.x is a separate decision.
- Tika 2+ parses in a forked child process by default, so a parser that hangs or runs out of memory restarts the child, not the server. Keep that default; write down the per-file task timeout (`taskTimeoutMillis`) in a `tika-config.xml` mounted from `docker/`, or as command flags. The value comes from the spike and must be below the client's timeout. *Spike:* `docker/tika/tika-config.xml`, mounted at `/tika-config.xml` (command `-c /tika-config.xml`): `taskTimeoutMillis` 60000, child heap `-Xmx1g`, and only the `meta`, `tika` and `version` endpoints enabled. The health check is `wget` on `http://127.0.0.1:9998/version`.
- `up.ps1` starts it; `docker/README.md` gets a "Tika (extraction)" section like Gotenberg's (URL, flags, what each answers, the no-network note).
- Settings: `Extraction:Tika:BaseUrl` = `http://localhost:9998/` in the processing worker's `appsettings.json`, next to `Conversion:Gotenberg:BaseUrl` (which lives there, not in `appsettings.Development.json`).

### The client (ING-5a)

`src/Scrinium.Infrastructure/Extraction/Tika/TikaExtractor.cs`, a typed `HttpClient`. Copy the shape of `GotenbergDocumentConverter` and its tests (`RecordingHttpMessageHandler`, no network).

Two interfaces, one role each:
- **`IFileMetadataExtractor`** (exists): `ExtractAsync(stream, fileName, contentType, ct)` calls `PUT /meta`, parses the JSON (a value may be a string or an array of strings; each array item becomes its own pair, in order), and returns `TikaMetadataMapper.Map(...)`.
- **`IPageTextExtractor`** (new, `src/Scrinium.Core/Interfaces/`): `Task<IReadOnlyList<string>?> ExtractPageTextsAsync(Stream pdf, CancellationToken ct)`. It calls `PUT /tika` with `Accept: text/xml` (*spike:* `text/html` writes HTML named entities, which aren't XML) and returns one string per page, in page order, or `null` when Tika can't parse the file (see Errors). It counts only the `<div class="page">` elements directly inside `<body>`, and stops at the first body-level `<div class="embedded">` (*spike:* attachments come after the pages, and an attached PDF brings its own top-level page divs). Inside a page, link annotations (`div class="annotation"`) and nested `embedded` divs are left out. Form-field values (`div class="acroform"`) and the outline come after the last page and belong to no page, so they are left out. Whitespace is tidied: runs of spaces collapse to one, lines are kept (only block elements end a line), empty lines go, and the result is trimmed. A page with no text is `""`.
  - Parsing: `TikaPageTextReader`, an `XmlReader` with `DtdProcessing = Prohibit` and `XmlResolver = null`. No regex over HTML. *Spike:* Tika declares XML 1.1, which `XmlReader` refuses, and writes `&#0;` for an empty title, so the reader skips the declaration, sets `CheckCharacters = false`, and removes control characters from the text (PostgreSQL text can't hold `\0`).

Requests:
- Body: the file's bytes as `StreamContent`. Header `Content-Type`: the stored canonical type. *Spike:* Tika picks its parser from this header and does not re-check the bytes (a DOCX declared as PDF is a 422); safe because it is the type the API verified by signature. The user's file name is **never** sent, as with Gotenberg.
- `X-Tika-OCRskipOcr: true` and `X-Tika-Skip-Embedded: true` on every request (*spike:* the second keeps attachments out of the text, the pages and the metadata).
- *Spike, changed:* each request is sent once (`HttpResilience.DisableRetry`, as Gotenberg's). When a parse runs past `taskTimeoutMillis`, Tika drops the connection, which looks like any network error; with HTTP retries a hostile file would be parsed up to 4 times per stage attempt. The stage's own retry is enough.

Errors (confirmed by the spike, `docs/benchmarks/ING-5.md`):

| Tika answers | Client does | The Extract stage then |
|---|---|---|
| 200 | returns the result | stores it |
| 422 (Tika can't parse the file: needs a password, not the declared type, empty. *Spike:* a damaged PDF is **not** a 422; Tika returns the pages it recovered, so the page-count check catches it) | metadata: returns `[]` and logs; page text: returns `null` and logs | stores the file without metadata or page text. The upload still succeeds (it was already split, so the file is readable). |
| 415 or another 4xx (none seen in the spike), or a 200 whose body isn't valid JSON / XML | throws `ExtractionFailedException` (new, in the same folder) | same as 422, logged as a warning |
| 5xx, timeout, connection refused or dropped (sent once, no HTTP retry) | throws `HttpRequestException` (with the status for a 5xx) / `TimeoutRejectedException` | **retries the stage** (the job's backoff, `MaxAttempts`), then fails the job like any stage. See review question 3. |

Timeouts: `HttpResilience.ExtractionSection = "Http:Resilience:Extraction"`, with `ExtractionTotalTimeout` and `ExtractionAttemptTimeout` = 90 s each (one attempt; Tika's own limit is 60 s, so it answers first). *Spike:* the slowest case was 0.77 s for the 3.6 MB booklet. Two calls per file stay well inside the 10-minute lease.

### Key mapping (ING-5a)

`src/Scrinium.Core/Ingestion/TikaMetadataMapper.cs`, pure and static, tested directly (copy `UploadValidator`'s test style). Input: the raw (key, value) pairs in Tika's order. Output: `MetadataEntry` pairs, before `FileMetadataPolicy`.

1. **Drop** the keys that describe the parse, not the file (case-insensitive): `X-TIKA:*`, `X-Parsed-By`, `Content-Type`, `Content-Length`, `Content-Encoding`, `resourceName`, `access_permission:*`, `pdf:charsPerPage`, `pdf:unmappedUnicodeCharsPerPage`. *Spike adds:* `Content-Type-Override`, `dc:format`, `pdf:totalUnmappedUnicodeChars`, `pdf:overallPercentageUnmappedUnicodeChars`, `pdf:ocrPageCount`, `pdf:annotationTypes` (random ids), and the images' `File Name`, `File Size`, `File Modified Date` (they describe Tika's temporary copy, not the file).
2. **Map** to the well-known keys (`FileMetadataKeys`):

   | Tika key | Key |
   |---|---|
   | `dc:title` | `title` |
   | `dc:creator` | `author` (each value its own pair) |
   | `meta:keyword` | `keyword` (each value its own pair; split at `,` and `;`, trimmed, empty ones dropped; review question 4) |
   | `pdf:docinfo:subject`; without it, the `dc:subject` value that isn't the keyword string or one of the keywords (none when `xmp:dc:subject` exists) | `subject` |
   | `dcterms:created` | `created` |
   | `dcterms:modified` | `modified` |
   | `xmp:CreatorTool` | `creator_app` |

   *Spike:* `dc:subject` mixes the Subject and the keywords in both PDF and Office files, and `dc:description` is the Subject in a PDF but the Comments in an Office file, so neither maps directly. The well-known pairs come first in the output, in the table's order, so the 200-pair limit never cuts them.

   Dates are rewritten as `FileMetadataKeys.DateFormat` (UTC, to the second). A value with an offset is converted to UTC. A value with no zone is taken as UTC. A date that doesn't parse stays, under its raw key (`dcterms.created`), and the indexer ignores it as today.
3. **Duplicates:** after mapping, drop a pair whose key and value both equal an earlier pair. *Spike, widened:* Tika repeats values under `pdf:docinfo:*`, `xmp:*`, `*:x-default`, `dc:subject` and `dc:description`. Such a pair is dropped when its value equals the value of a mapped pair, of a key used for mapping, or of any other kept pair (e.g. `pdf:docinfo:producer` and `xmp:pdf:Producer` go, `pdf:producer` stays). Otherwise it stays (`pdf.docinfo.trapped`, an Office `dc.description`).
4. **Everything else:** `:` becomes `.`, then the key passes to `FileMetadataPolicy` unchanged (`pdf:Producer` → `pdf.producer`, `tiff:ImageWidth` → `tiff.imagewidth`).

`FileMetadataPolicy.IsLocationKey` adds: any dot-separated part equal to `geo` (so `geo.lat`, `geo.long`, `geo.alt` are dropped), plus the keys the spike finds that hold location in another form (e.g. `exif:GPS…` is already caught by the `gps` prefix rule). *Spike:* images give `geo:lat`, `geo:long` and `GPS:GPS Latitude` (→ `gps.gps_latitude`, caught by the prefix rule); nothing else.

### The pipeline (ING-5b)

**Page texts move from Split to Extract.** The splitter extracts no text (ING-1), so `SplitStage` writes no `PageTexts` rows today. After this task:
- `SplitStage` stops writing page texts. It drops `ReplacePageTextsAsync` and the `Text` handling. `PageRenditions.Text` is removed if nothing else uses it (check first; the mock splitter's synthetic text goes with it).
- `ExtractStage` takes `IPageTextExtractor` as well:
  1. Metadata from the original (as now, through the policy).
  2. Page text from `PagesFile`, **only when it is a PDF** (`ContentTypes.Pdf`). JPEG, PNG and TIFF pages get no rows, so ING-3 can tell "not tried" from "tried, empty".
  3. If Tika's page count differs from `PageCount`, store **no** page text and log a warning. Text on the wrong sheet is worse than none. ING-3 then OCRs those pages.
  4. Metadata, page texts, `MarkReady` and the move to Attach commit in one transaction, as now. `ReplacePageTextsAsync` keeps a retried stage idempotent.
- An empty text `""` means "the PDF page has no text layer". `INGESTION.md` §2 already says so; ING-3 will OCR those pages and record `text_source`.
- A reused file (dedup) starts at Attach, as now, and reuses the stored texts.

**Registration** in `src/Scrinium.Processing/Program.cs`: one typed client `TikaExtractor` with `AddScriniumResilience(..., HttpResilience.ExtractionSection)`, and both interfaces resolved to it. `MockFileMetadataExtractor` stays in `Scrinium.Ingestion` for the unit and SQLite tests (`IngestionHarness`) that use it; only its registration and the `TODO` go. Its doc comment changes from "replace with Tika" to "a stand-in for tests".

**Search** needs no change. `SolrSheetDocument` already indexes `page_text` when present and the metadata fields from `file_meta`.

**Docs:** `INGESTION.md` §2 and §3 (where text and metadata come from), `docs/ARCHITECTURE.md` (Extraction line "planned" → done; the Page text glossary row: "Synthetic until OCR" is wrong; the Stage row: Split no longer writes page texts, Extract does), `docker/README.md`, `third-party/`.

## Done when

**ING-5a:**
- `docs/benchmarks/ING-5.md` holds the spike's results. This spec is updated where they differ from it.
- `docker-compose.yml` runs the pinned Tika image with a health check; `up.ps1` waits for it; `ContainerImages.Tika` equals the tag.
- `TikaMetadataMapper` is covered by `TikaMetadataMapperTests`: each mapping row, a multi-valued `dc:creator`, keyword splitting, a date with an offset → UTC, an unparseable date kept under its raw key, the drop list, duplicate removal, `:` → `.`, empty input.
- `FileMetadataPolicyTests` covers `geo.lat`, `geo.long` and a key with `geo` inside a word that must stay (e.g. `geometry` or `pdf.geography`).
- `TikaExtractorTests` (fake handler): the request (method, path, `Accept`, `X-Tika-OCRskipOcr`, `Content-Type`, no file name), JSON with string and array values, XHTML with three pages and a nested embedded div that is left out, an empty page, a 422 (→ `[]` / `null`), a 415 (→ `ExtractionFailedException`), a 500 (→ throws).
- `HttpResilienceTests` covers the extraction section's timeouts.
- Container tests (`TikaExtractionTests`, `TikaFixture`, real Tika): a 3-page `SyntheticPdf` → three texts holding each page's known line; a `SyntheticDocx` with a title → `title` after mapping; an image with GPS EXIF → no location pair after the policy (if the spike found an easy way to make one); a truncated PDF → `null`. *Spike:* a truncated PDF gives the recovered pages, so `null` is tested with a PDF that needs a password, and the truncated case checks that the page count differs. Also: a PDF with an attached PDF → only its own pages; a PDF Info dictionary → each value once under its well-known key; GPS images made by `SyntheticGeoImages` (TIFF and JPEG).
- Notices in `third-party/` (Apache Tika, Apache 2.0, with its NOTICE file).
- Definition of done passes, including `.\docker\container-tests.ps1`.

**ING-5b:**
- `ExtractStage` stores page texts from `IPageTextExtractor` for a PDF original and for an Office file's conversion. It stores none for images, none when the page count differs, and none (with metadata still stored) when the extractor returns `null`. A 5xx retries the stage. Covered in `IngestionPipelineTests` / `ConversionPipelineTests` (SQLite, Moq `IPageTextExtractor`).
- `SplitStage` writes no page texts; its tests are updated, not weakened.
- The processing worker uses `TikaExtractor`; the mock is registered nowhere in production code.
- `DocumentIngestionTests` (container) still pass with the stage change.
- UI live check `PageTextSearchCheck`: uploads a fresh `SyntheticPdf` with a unique word on page 2, waits for it to be indexed, searches for the word in `MainWindow`, sees one hit with a snippet that contains the word, and opens it on page 2. Screenshots looked at.
- Docs updated as listed above. The dev stack is reset (`down.ps1 -Volumes`, `up.ps1`) so no upload keeps synthetic metadata; say so in the notes.
- Definition of done passes, including `.\docker\container-tests.ps1`.

## Files

ING-5a:
- `docker-compose.yml`, `docker/up.ps1`, `docker/README.md`, `docker/tika/tika-config.xml`
- `src/Scrinium.Core/Interfaces/IPageTextExtractor.cs` (new)
- `src/Scrinium.Core/Ingestion/TikaMetadataMapper.cs` (new), `FileMetadataPolicy.cs`
- `src/Scrinium.Infrastructure/Extraction/Tika/TikaExtractor.cs`, `TikaPageTextReader.cs`, `ExtractionFailedException.cs` (new)
- `src/Scrinium.Infrastructure/Http/HttpResilience.cs`
- `tests/Scrinium.Core.Tests/TikaMetadataMapperTests.cs` (new), `FileMetadataPolicyTests.cs`
- `tests/Scrinium.Infrastructure.Tests/TikaExtractorTests.cs`, `TikaPageTextReaderTests.cs`, `FakeTika.cs` (new), `HttpResilienceTests.cs`
- `tests/Scrinium.Containers.Tests/TikaFixture.cs`, `TikaExtractionTests.cs`, `SyntheticGeoImages.cs` (new), `ContainerImages.cs`, `ContainerImagesTests.cs`, `AssemblyFixtures.cs`, `RepositoryRoot.cs`, `SyntheticOfficeFiles.cs` (a DOCX with core properties)
- `src/Scrinium.Processing/appsettings.json` (`Extraction:Tika:BaseUrl`)
- `docs/benchmarks/ING-5.md` (new), `third-party/`

ING-5b:
- `src/Scrinium.Infrastructure/Services/Processing/ExtractStage.cs`, `SplitStage.cs`
- `src/Scrinium.Core/Interfaces/PageRenditions.cs` (if `Text` goes), the mock splitter
- `src/Scrinium.Processing/Program.cs`
- `src/Scrinium.Ingestion/MockFileMetadataExtractor.cs` (doc comment only)
- `tests/Scrinium.Ingestion.Tests/` (pipeline and harness), `tests/Scrinium.Containers.Tests/DocumentIngestionTests.cs`
- `src/Scrinium.Desktop.LiveCheck/Checks/PageTextSearchCheck.cs` (new), `Program.Checks`
- `INGESTION.md`, `docs/ARCHITECTURE.md`

## Out of scope

- OCR, `text_source`, and deciding when a nearly empty page counts as "no text" (ING-3).
- Per-document language and per-language text fields (SEARCH-5). Tika's `dc:language` is stored as an ordinary free key (`dc.language`) for now.
- Text of images and of Office originals beyond their PDF conversion. Text of attachments embedded in a PDF.
- Gotenberg's ExifTool route as a second extractor (only measured in the spike).
- Showing metadata in the client (no UI change except the live check).
- Any Solr schema change.
- Network isolation of Tika in deployments: note it in `docker/README.md` and as an OPS follow-up in `PLAN.md`, like Gotenberg's.

## Review questions

Recommendations first; the user's answer replaces them. **Answered 2026-12-21: the user approved every recommendation** (1: newest 3.x `-full`, which was `3.4.0.0-full`; 2: measure only, ExifTool not called; 3: a 5xx or unreachable Tika retries the stage, then fails the job; 4: split keywords at `,` and `;`; 5: page text in the Extract stage; 6: no text on a page-count mismatch).

1. **Image tag.** Recommended: the newest `apache/tika:<3.x>-full` tag at pull time. `-full` includes Tesseract and its language packs, which ING-3 needs. One image serves both items, and ING-5 switches OCR off per request. The cost is a bigger image (about 1 GB more than the plain one). Alternative: the plain tag now, `-full` in ING-3.
2. **ExifTool.** Recommended: measure only, and don't call Gotenberg's metadata route unless the spike shows Tika misses something that matters (then ask).
3. **Tika down.** Recommended: a 5xx or an unreachable Tika retries the stage with the job's backoff, then fails the job (like Gotenberg). The upload then fails visibly instead of silently losing its text. Alternative: keep today's "metadata is optional" rule for every error and store the file without text or metadata.
4. **Keyword splitting.** Recommended: split a `meta:keyword` / `dc:subject` value at `,` and `;` into separate `keyword` pairs (PDF and Office store all keywords in one string), trimmed, empty ones dropped.
5. **Page text from Split to Extract.** Recommended as written: page text is read in the Extract stage, and `SplitStage` and `PageRenditions.Text` lose their unused text path. Alternative: a new `Text` stage between Split and Extract (one more enum value and stage class, but no change to Extract).
6. **Page count mismatch.** Recommended: store no text for the file and log a warning (ING-3 OCRs it). Alternative: store the texts of the first `min(count)` pages.