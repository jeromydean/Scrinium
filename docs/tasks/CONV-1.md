# CONV-1: Office and text formats through Gotenberg

**PLAN item:** Roadmap §6 "Ingestion", CONV-1 (scope agreed with the user 2026-12-19); decision row "Gotenberg for format conversion" in `docs/ARCHITECTURE.md`. Needs ARCH-3 (done) and ING-1 (done: the real splitter counts a conversion's pages). **Status:** CONV-1a and CONV-1b done 2026-12-21; CONV-1c open. The user accepted every recommendation under "Review questions" on 2026-12-21 (tag: the newest 8.x, `8.40.0`).

**Goal:** A user can upload DOC, DOCX, RTF, ODT, TXT, XLS, XLSX, ODS, PPT, PPTX and ODP files. The processing worker converts each one to PDF through Gotenberg and stores the PDF as a conversion of the original. The real splitter then counts and renders its pages, so the upload becomes sheets like any PDF. Files that can't or mustn't be converted are rejected with a clear reason: macro-enabled, password-protected, corrupt, mislabelled, or too slow to convert.

**Why it is split:** the whole item is about 30 files. It is one design built in three steps. Each step leaves the system working and verifiable on its own. Do them in order, one conversation each unless the user says otherwise. Check the Definition of done at the end of every step.
- **CONV-1a: Gotenberg and its client.** The container in the dev stack, a typed `IDocumentConverter` over HTTP, and container tests against the real Gotenberg. Nothing calls it yet.
- **CONV-1b: the Convert stage.** The data model and pipeline changes that turn an original into a pending conversion, then pages, then sheets. Driven by unit and SQLite tests with a mocked converter. Uploads still accept only PDF, JPEG, PNG and TIFF, so nothing reaches the stage yet in a running system.
- **CONV-1c: open the door.** API validation of the new formats, the worker's content inspection, the desktop client's file rules, docs, and an end-to-end UI live check.

## Decisions already made (don't revisit)

- **Scope (the user, 2026-12-19).**
  - **In:** word processing DOC, DOCX, RTF, ODT, TXT; spreadsheets XLS, XLSX, ODS; presentations PPT, PPTX, ODP.
  - **Out:** CSV; HTML and Markdown (Gotenberg's Chromium route, its own design); email EML/MSG (its own item); BMP, GIF, WebP and HEIC (image path); XPS/OXPS (LATER-5).
  - **Macro-enabled** DOCM, XLSM and PPTM (and DOTM, XLTM, POTM, PPSM) are **rejected with their own message**, not just "unknown type".
- **Converter: Gotenberg** (the user, 2026-12-19), a container called over plain HTTP with a typed `HttpClient` and **no .NET package**. Pin the image version like the other containers. Add its notices (Gotenberg MIT, LibreOffice MPL-2.0) to `third-party/`.
- **Conversion runs in the processing worker,** as a `Convert` stage of the ARCH-3 pipeline, never in the API. The API reads only the first 8 bytes of an upload, as today. Everything that parses inside a file (ZIP entries, text encoding) happens in the processing worker.
- **Storage model (already in the code and in INGESTION.md):**
  - The original is kept unchanged, with `PageCount` NULL.
  - The PDF is a second `SourceFiles` row (`SourceFile.CreateConversion`, `ConvertedFromId` = the original). Sheets point at the conversion.
  - Metadata is stored on the original. The search index already follows a conversion to its original (`SearchIndexConsumer`, `SolrSheetDocument`).
  - Renditions are keyed by the conversion's id, so RENDER-1 renders on request with no change. `DocumentRenderer` picks the format from the bytes, not the name, so a conversion named `Report.docx` is still split as a PDF.
- **Dedup stays on the original's hash.** A re-upload of the same DOCX reuses the stored original and its conversion (its job only attaches). `FindOriginalByContentHashAsync` already ignores conversions.
- **Development phase: no data migration** (AGENTS.md). One EF migration (a unique index, CONV-1b). Reset the dev stack after CONV-1b, and say so in the notes.
- **Resilience:** the client uses `AddScriniumResilience` with its own section `Http:Resilience:Conversion` (ARCH-3c).
- **Fonts are CONV-2.** CONV-1 uses the stock Gotenberg image. Layout differences from Word are expected and accepted (decision row).
- **Text and metadata are not extracted here** (ING-5 reads the original with Tika). The conversion's pages get `Text = null` from the splitter, as for PDFs today.

## Design

### Formats

One table in `ContentTypes`; every other list (client, filters, docs) follows it.

| Format | Canonical content type | Extensions | Also accept declared | Signature family |
|---|---|---|---|---|
| DOC | `application/msword` | `.doc` | | OLE2 |
| DOCX | `application/vnd.openxmlformats-officedocument.wordprocessingml.document` | `.docx` | | ZIP, or OLE2 (encrypted, see below) |
| RTF | `application/rtf` | `.rtf` | `text/rtf` | `{\rtf` |
| ODT | `application/vnd.oasis.opendocument.text` | `.odt` | | ZIP |
| TXT | `text/plain` | `.txt` | | none (see TXT) |
| XLS | `application/vnd.ms-excel` | `.xls` | | OLE2 |
| XLSX | `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet` | `.xlsx` | | ZIP or OLE2 |
| ODS | `application/vnd.oasis.opendocument.spreadsheet` | `.ods` | | ZIP |
| PPT | `application/vnd.ms-powerpoint` | `.ppt` | | OLE2 |
| PPTX | `application/vnd.openxmlformats-officedocument.presentationml.presentation` | `.pptx` | | ZIP or OLE2 |
| ODP | `application/vnd.oasis.opendocument.presentation` | `.odp` | | ZIP |

Signatures:
- **OLE2:** `D0 CF 11 E0 A1 B1 1A E1`.
- **ZIP:** `50 4B 03 04` (`PK\3\4`). An empty archive (`PK\5\6`) is not accepted.
- **RTF:** `7B 5C 72 74 66` (`{\rtf`).

`FileSignature.HeaderLength` stays 8.

New in `ContentTypes`:
- `NeedsConversion(string contentType)`: true for every row above, false for PDF, JPEG, PNG and TIFF.
- `ConversionExtension(string contentType)`: the canonical extension, e.g. `.docx`. Gotenberg chooses LibreOffice's import filter by the file's extension, so the Convert stage sends `document<ext>`. It never sends the user's file name: no odd characters reach Gotenberg, and the extension can't disagree with the type the API checked.
- `Normalize(string? declared)`:
  - Trims, lowercases and drops parameters, so `text/plain; charset=utf-8` becomes `text/plain`.
  - Maps the aliases (`text/rtf`) to the canonical type.
  - The canonical type is what is stored in `SourceFiles.ContentType`.
- `FromExtension` learns the new extensions.

### API validation (CONV-1c)

`UploadValidator.Validate` takes the file name too: `Validate(long length, string? contentType, string? fileName, ReadOnlySpan<byte> header)`. The endpoint passes `file.FileName`. Checks, in order:

1. Empty, then over 50 MB. Both unchanged.
2. **Macro-enabled extension** (`.docm .dotm .xlsm .xltm .pptm .potm .ppsm`): "Macro-enabled Office files (DOCM, XLSM, PPTM) are not accepted. Save the file without macros and upload it again."
3. The declared type, after `Normalize`, must be in the table or one of the four existing types. Otherwise the existing "Invalid file type" message, listing the formats by name (PDF, JPEG, PNG, TIFF, DOC, DOCX, ...) rather than 15 MIME types.
4. **For the new types only:** the file name's extension must be one of that type's extensions. Otherwise: "The file name's extension does not match its type {type}." The four existing types keep accepting any name, as today.
5. The header must match the type's signature family:
   - OOXML types accept ZIP or OLE2.
   - TXT has no signature. Its header must contain no NUL byte (this rejects UTF-16 without a BOM and most binaries early), unless it starts with a UTF-16 BOM (`FF FE` or `FE FF`).
   - Otherwise the existing "content does not match" message.

The API does not open the archive. A DOCX that is really an XLSX, or an XLS that is really an Outlook `.msg`, passes here and is caught in the worker (inspection) or by the conversion.

### Inspection in the worker (CONV-1c)

`OfficeFileInspector` in `src/Scrinium.Ingestion/Conversion/` is a pure class: bytes in, a result out. It uses only `System.IO.Compression`, no package. The Convert stage calls it before Gotenberg. It throws `IngestionRejectedException` (the job fails at once, with the message shown to the uploader) as follows:

- **OOXML with an OLE2 signature:** Office stores a password-protected DOCX, XLSX or PPTX as an OLE2 file holding an `EncryptedPackage`, so an OOXML type with the OLE2 signature is encrypted. Message: "Password-protected files are not accepted. Remove the password and upload the file again."
- **OOXML ZIP:**
  - Read `[Content_Types].xml`. A missing file, or XML that doesn't parse (`XmlReader` with `DtdProcessing.Prohibit`, `XmlResolver = null`), means "The file is damaged or is not a {DOCX} file."
  - The main part's content type must belong to the declared family. For example, DOCX needs `...wordprocessingml.document.main+xml` or `...wordprocessingml.template.main+xml`. A macro-enabled main part (`application/vnd.ms-word.document.macroEnabled.main+xml`, the Excel and PowerPoint ones too) gets the macro message.
  - An entry named `vbaProject.bin` anywhere also gets the macro message.
  - A ZIP of the wrong family, e.g. an XLSX renamed `.docx`: "The file's content is not a {DOCX} file."
- **ODF ZIP:**
  - The `mimetype` entry must exist and hold exactly the declared type.
  - `META-INF/manifest.xml` containing an `encryption-data` element means the password message.
  - A `Basic/` folder holding scripts gets the macro message. See review question 3.
- **ZIP bombs:**
  - At most 10,000 entries.
  - The declared uncompressed size of `[Content_Types].xml`, `mimetype` and `manifest.xml` is at most 10 MB each. The inspector only reads those parts.
  - The total declared uncompressed size is at most 1 GB.
  - Over a limit: "The file is damaged or too large to convert."
- **Legacy OLE2 (DOC, XLS, PPT) and RTF:** no inspection beyond the signature. A password-protected DOC or XLS, or a renamed `.msg`, fails in Gotenberg and is rejected from its answer (below). Legacy files with VBA macros are accepted; see review question 3.
- **TXT:**
  - Valid UTF-8 (optional BOM) with no NUL character, or UTF-16 LE/BE with a BOM. Decode strictly (`throwOnInvalidBytes: true`).
  - Otherwise: "Text files must be UTF-8 or UTF-16 with a byte order mark."
  - The inspector returns the text re-encoded as **UTF-8 with a BOM**, and the stage sends those bytes to Gotenberg, so LibreOffice doesn't guess the encoding. The stored original stays byte-for-byte what was uploaded.

Each limit and message is a constant in `ConversionLimits` (`src/Scrinium.Ingestion/Conversion/`), with a test each.

### Gotenberg service (CONV-1a)

- `docker-compose.yml` gets a `gotenberg` service:
  - Image `gotenberg/gotenberg:<exact tag>`, see review question 1.
  - `container_name: scrinium-gotenberg`, port `3000:3000`.
  - A healthcheck on `GET /health`.
- Command flags (check each name against the pinned version's `gotenberg --help` and docs, since they have changed between majors):
  - `--api-timeout=120s`: Gotenberg's own limit per request.
  - `--webhook-disable=true`: Gotenberg must never call out to a URL given in a request.
  - `--chromium-disable-routes=true`: the HTML route is out of scope, and HTML can fetch remote resources.
  - `--libreoffice-restart-after=10`: the default. Write it down so it is visible.
- **No outbound network in production.** A document can link to remote images that LibreOffice may try to fetch. In the dev stack this is accepted. Add a PLAN item (`- [ ]`, OPS area): "Run Gotenberg with no egress in deployments (internal network only)". It is not done here.
- `ContainerImages.Gotenberg` gets the same tag. `ContainerImagesTests` already checks that compose and the tests agree.
- `docker/README.md`: URL, purpose, the flags.
- `third-party/`: Gotenberg (MIT) and LibreOffice (MPL-2.0) notices. The image is used unmodified; record its tag.

### Converter client (CONV-1a)

- **`IDocumentConverter`** in `src/Scrinium.Core/Interfaces/`:
  `Task<ConvertedDocument> ConvertToPdfAsync(Stream content, string extension, CancellationToken ct)`.
  `ConvertedDocument` is a disposable holder of a temp file stream, like `RenderedPages`, so a 200 MB PDF isn't held as one `byte[]`.
- **`GotenbergDocumentConverter`** in `src/Scrinium.Infrastructure/Conversion/Gotenberg/`. Copy the shape of `SolrSearchService` and test it like `SolrSearchServiceTests` (`RecordingHttpMessageHandler`, no network).
  - `POST forms/libreoffice/convert`, `multipart/form-data`, one part named `files` with file name `document<extension>`. The file name is a constant plus a value from the `ContentTypes` table, never user input. Build the body with `MultipartFormDataContent`, not by hand.
  - Form options: see review question 2 for spreadsheets. Nothing else is sent: no PDF/A, no merge, no metadata writing.
  - **`HttpResilience.DisableRetry` on the request.** The stage's own retry (5 attempts with backoff) is the retry. HTTP retries on top would mean up to 20 conversions of a hostile file.
  - New section `HttpResilience.ConversionSection = "Http:Resilience:Conversion"`, with its own defaults: attempt timeout **150 s** (longer than Gotenberg's 120 s, so Gotenberg's own timeout answers first) and total timeout **150 s**. Change `AddScriniumResilience` so that each section picks its defaults from one small table instead of the `storage ? :` test.
  - Base URL from `Conversion:Gotenberg:BaseUrl` (`http://localhost:3000/` in the processing worker's `appsettings.json`), through `BaseAddress.Create`.
  - **Answers:**

    | Answer | Result |
    |---|---|
    | 200 | The body, read with a cap of `ConversionLimits.MaxOutputBytes` (200 MB). It must start with `%PDF-`. Otherwise `ConversionFailedException` (a retryable error). Over the cap: `IngestionRejectedException` "The converted document is too large." |
    | 400 | `IngestionRejectedException`. If the body mentions a password (check the pinned version's actual wording in the spike and match on that, not a guess), the password message. Otherwise "The file could not be converted. It may be damaged or not a {format} file." Gotenberg's body text is logged, never shown to the user. |
    | 503 or a timeout (Gotenberg's `--api-timeout`, or ours) | `ConversionFailedException`. Retried by the stage, failed after 5 attempts with the generic error. |
    | Any other status, a network error, an open circuit | `ConversionFailedException` or the original exception, retried by the stage. |

  - Log the `Gotenberg-Trace` response header with every failure (`[LoggerMessage]`).
- Register it in `src/Scrinium.Processing/Program.cs` only. The API and Worker never reference Gotenberg.

**Spike, at the start of CONV-1a, results written to `docs/benchmarks/CONV-1.md`.** Against the pinned image, with synthetic files only, record for each case the status, the body text, the time, and the page count of the result:
- a small DOCX, XLSX, PPTX, ODT, ODS, ODP, RTF and TXT (generated by the test helper below);
- a TXT with non-ASCII text in UTF-8 without a BOM, and in UTF-8 with a BOM, to confirm the BOM is needed;
- a password-protected DOCX and a password-protected DOC or XLS, if the user can supply synthetic ones (see review question 4);
- a corrupt DOCX (truncated ZIP), and a PNG renamed `.docx`;
- a 3-sheet XLSX with and without each spreadsheet option.

The 400 mapping and review question 2 are settled from these results. If a result contradicts this spec, stop and ask.

### Pipeline (CONV-1b)

- **Stage order:** `IngestionStage.Convert` is added before `Split` in the enum. It is stored by name, so existing rows are unaffected.
  - `IngestionStages.First(bool ownsSourceFile, string contentType)` returns `Attach` for a job that doesn't own its file (as today), `Convert` when `ContentTypes.NeedsConversion(contentType)`, else `Split`.
  - `Next(Convert)` is `Split`.
  - `DocumentIngestionService` passes the stored type. `UploadStatus.StateOf` needs no change (Convert means "Processing").
- **`SourceFile` changes:**
  - A second `CreateConversion(Identity id, SourceFile original, string blobKey, long sizeBytes, string contentHash)` creates the conversion **`Pending` with `PageCount` NULL**. This mirrors the two `CreateOriginal` overloads. The existing overload (Ready, with a page count) stays for tests and tools.
  - It throws `ArgumentException` when `original` doesn't need conversion (`ContentTypes.NeedsConversion`). This is a new check in both overloads, so update the tests that build conversions of a PDF.
  - `MarkSplit` and `MarkReady` work on a conversion as on an original.
- **Repository:** `ISourceFileRepository.FindConversionAsync(Identity originalId, CancellationToken ct)`. Copy `OutboxRepository`'s shape and test it with SQLite like `SourceFileRepositoryTests`.
- **EF:** a unique index on `ConvertedFromId` (filtered `IS NOT NULL`, so originals are unaffected), so an original can never get two conversions. One migration, `UniqueConversionPerOriginal`.
- **`ConvertStage`** (`src/Scrinium.Infrastructure/Services/Processing/`, copy `SplitStage`'s shape):
  1. Load the original (missing: reject, as the other stages do). Read the blob with `SourceBlobs.ReadAsync`.
  2. In CONV-1c, `OfficeFileInspector` runs here and gives the bytes to send (TXT re-encoded). In CONV-1b the stage sends the original bytes. Put the inspector behind a small `IConversionInputPreparer` boundary so CONV-1b's tests can mock it, and CONV-1c only swaps the registration.
  3. `IDocumentConverter.ConvertToPdfAsync(bytes, ContentTypes.ConversionExtension(original.ContentType), ct)`.
  4. Hash the PDF (SHA-256, lowercase hex), upload it with `UploadBlobAsync(..., ContentTypes.Pdf)` and `DisableRetry` semantics as the upload uses today.
  5. One transaction: add `SourceFile.CreateConversion(...)` (Pending), then `AdvanceAsync` to `Split`.
     - Lease lost: roll back and delete the blob.
     - Any exception after the upload: delete the blob (best effort, logged), then rethrow, the same pattern as `DocumentIngestionService`.
- **The file the pages come from:** a small helper `PagesFile` (in `Processing/`, used by Split, Extract, Attach and failure handling): for an original that needs conversion, its conversion (from `FindConversionAsync`); otherwise the original itself.
  - **Split:** splits and renders `PagesFile`, calls `MarkSplit` on it, and writes page texts under its id. No conversion for a type that needs one: `InvalidOperationException` (a bug, retried, then failed).
  - **Extract:** reads metadata from the **original** (unchanged). In the same transaction it marks the original Ready **and** the conversion Ready.
  - **Attach:** waits on and checks the **original's** status as today. Then it takes `PagesFile` (must be Ready with a page count) and creates sheets with `SourceFileId = conversion.Id`.
  - **Failure (`IngestionPipeline.FailAsync`):** when the job owns its file, a Pending conversion is marked Failed together with the original.
- **Lease:** `ProcessingOptions.LeaseDuration` is 10 minutes. A conversion is at most about 150 s plus the blob upload, so no change. Write that down in a comment next to the conversion timeout.

### Desktop client (CONV-1c)

- `UploadFileRules`: the new extensions and their canonical types, from one table. The macro-enabled extensions get the macro message before the upload. `WrongTypeMessage` lists the accepted formats by name.
- `AvaloniaFilePicker.DocumentFiles`: add the patterns and MIME types. Label: "Documents and images".
- `SearchFileTypes`: add rows. See review question 5 for grouping.
- No viewer change: sheets point at a PDF.

### Docs (CONV-1c)

- `INGESTION.md` §2: the formats, the signature rules, the extension rule, the macro and password rejections, and TXT encodings. §1: the Convert stage.
- `docs/ARCHITECTURE.md`: the source-file glossary entry (a conversion is Pending until split). Mention `Http:Resilience:Conversion` in the resilience decision row.
- `docker/README.md` (CONV-1a).

## Steps

### CONV-1a: Gotenberg and its client

**Done 2026-12-21.** Differences from the text below, all decided with the user:
- The spike found that Gotenberg answers a damaged file with **500**, not 400 (`docs/benchmarks/CONV-1.md`). The user kept the table as written: a 500 is a `ConversionFailedException`, retried by the stage. The 400 password mapping matches `password-protected`, which Gotenberg 8.40.0 really says for DOCX, XLSX and ODT. Legacy DOC and XLS with a password are a 500 (follow-up CONV-3).
- `ConversionLimits` is in `src/Scrinium.Core/Ingestion/` (the converter in Infrastructure needs it, and Infrastructure doesn't reference `Scrinium.Ingestion`). CONV-1c puts the inspector's limits there too, and `OfficeFileInspector` stays in `Scrinium.Ingestion`.
- `ContainerTheory` doesn't exist, so the six Office formats are one `[ContainerFact]` that loops.

**Done when:**
- `docker-compose.yml` runs the pinned Gotenberg with the flags above. `.\docker\up.ps1` starts it healthy, and `ContainerImagesTests` passes with `ContainerImages.Gotenberg`.
- The spike's results are in `docs/benchmarks/CONV-1.md`, and the 400 mapping matches what Gotenberg actually answered.
- `GotenbergDocumentConverter` unit tests (fake handler) cover:
  - the request: route, part name, file name `document.docx`, no user file name anywhere in the body, and `DisableRetry` set;
  - 200 with a PDF;
  - 200 with a non-PDF body (`ConversionFailedException`);
  - 200 over the cap (rejected);
  - 400 with the password wording (password message);
  - 400 otherwise (generic rejection, body not in the message);
  - 503 (`ConversionFailedException`);
  - cancellation passed through.
- `HttpResilience` tests cover the conversion section's defaults (150 s / 150 s) and that an override in `Http:Resilience:Conversion` wins.
- Container test `GotenbergConversionTests` (`[ContainerFact]`, own Testcontainers `ContainerBuilder` like `SolrFixture`):
  - Converts a generated DOCX, XLSX, PPTX, ODT and a UTF-8-with-BOM TXT. Each result starts with `%PDF-` and has at least 1 page, counted with the real splitter (`DocumentRenderer` / PDFium, as `RealSplitterStorageTests` does).
  - A truncated DOCX gets `IngestionRejectedException`.
- A test helper `SyntheticOfficeFiles` (in the container test project; a copy in `Scrinium.Ingestion.Tests` for CONV-1c's inspector tests is fine) writes minimal valid DOCX, XLSX, PPTX, ODT, ODS and ODP files with `System.IO.Compression` and raw string literal XML. Obviously synthetic text only ("Scrinium synthetic page 1").
- Gotenberg and LibreOffice notices are in `third-party/`, and the OPS "no egress" item is in `PLAN.md`.
- Definition of done passes, including `.\docker\container-tests.ps1`.

**Files:** `docker-compose.yml`, `docker/README.md`, `third-party/`, `src/Scrinium.Core/Interfaces/IDocumentConverter.cs`, `ConvertedDocument.cs`, `src/Scrinium.Infrastructure/Conversion/Gotenberg/` (converter, `ConversionFailedException`), `src/Scrinium.Infrastructure/Http/HttpResilience.cs`, `src/Scrinium.Processing/Program.cs` + `appsettings.json` (registration only), `tests/Scrinium.Infrastructure.Tests/`, `tests/Scrinium.Containers.Tests/` (`ContainerImages`, `GotenbergFixture`, `GotenbergConversionTests`, `SyntheticOfficeFiles`), `docs/benchmarks/CONV-1.md`.

**Out of scope:** pipeline, `SourceFile`, validation, client. No new NuGet packages.

### CONV-1b: the Convert stage

**Done 2026-12-21.** Details the text below left open:
- `IngestionJob.Create` takes the stored content type (after `ownsSourceFile`), so the job's first stage comes from `IngestionStages.First(ownsSourceFile, contentType)`.
- `IConversionInputPreparer.Prepare(ReadOnlyMemory<byte> original, string contentType)` is synchronous and returns the bytes to convert (the inspector is pure). `PassThroughConversionInputPreparer` is in `src/Scrinium.Ingestion/Conversion/`; CONV-1c swaps the registration in `src/Scrinium.Processing/Program.cs`.
- The folder's namespace `Scrinium.Ingestion.Conversion` hides PDFtoImage's static `Conversion` class inside `Scrinium.Ingestion`, so `PdfPageRenderer` uses the alias `PdfiumConversion`.
- "The blob delete was attempted" for a converter rejection: no PDF was uploaded, so the test checks that the original is the only blob. The deletes of an uploaded PDF are covered by the lease-lost test and by a commit that fails after the upload (a second conversion breaks the unique index).
- `ContentTypes.ConvertibleTypes` lists the table's types (not in `AllowedUploadTypes`).

**Done when:**
- `IngestionStages` tests cover:
  - `First` for an owned DOCX (Convert), an owned PDF (Split), and a reused DOCX (Attach);
  - `Next(Convert) == Split`.
- `SourceFile` tests cover:
  - the Pending conversion overload (Pending, PageCount null, PDF type, points at the original);
  - a conversion of a PDF original throws `ArgumentException`;
  - `MarkSplit` then `MarkReady` on a conversion.
- `SourceFileRepository` SQLite test: `FindConversionAsync` finds the conversion, and returns null for an original without one.
- The migration `UniqueConversionPerOriginal` exists. A container test (in `MigrationTests` or `RepositoryTests`) shows that a second conversion of the same original is refused by PostgreSQL.
- Pipeline tests with a mocked `IDocumentConverter` and a fake splitter, over SQLite like `DocumentIngestionIntegrationTests`:
  - A DOCX upload ends `Done`. The original is Ready with PageCount null, the conversion is Ready with the splitter's page count, every sheet points at the conversion, and the metadata rows sit on the original.
  - A second upload of the same DOCX attaches to the same conversion, and the converter is called once.
  - The converter throws `IngestionRejectedException`: the job fails with that reason, the original is Failed, no conversion row remains, and the blob delete was attempted.
  - The converter throws `ConversionFailedException`: the job is retried later with an attempt counted.
  - Lease lost at the Convert commit: no conversion row, and the uploaded PDF blob is deleted.
  - Failure at Split after conversion: the original and the conversion are both Failed.
- The existing PDF, JPEG, PNG and TIFF pipeline tests pass unchanged (they never enter Convert).
- `IConversionInputPreparer` is registered with a pass-through implementation, which CONV-1c replaces.
- Dev stack reset noted in Current focus (new migration).
- Definition of done passes, including `.\docker\container-tests.ps1`.

**Files:** `src/Scrinium.Core/Models/IngestionStage.cs`, `src/Scrinium.Core/Ingestion/IngestionStages.cs`, `ContentTypes.cs` (`NeedsConversion`, `ConversionExtension`, the table; nothing is accepted yet), `src/Scrinium.Core/Models/SourceFile.cs`, `src/Scrinium.Core/Interfaces/ISourceFileRepository.cs` + `IConversionInputPreparer.cs`, `src/Scrinium.Infrastructure/Persistence/` (index, migration, repository), `src/Scrinium.Infrastructure/Services/Processing/` (`ConvertStage`, `PagesFile`, `SplitStage`, `ExtractStage`, `AttachStage`, `IngestionPipeline`), `src/Scrinium.Infrastructure/Services/DocumentIngestionService.cs`, `src/Scrinium.Processing/Program.cs`, tests beside each.

**Out of scope:** `UploadValidator`, the API endpoint, the inspector, the client. Uploads of the new types must still be refused by the API at the end of this step.

### CONV-1c: open the door

**Done when:**
- `ContentTypes` tests cover `Normalize` (parameters dropped, `text/rtf` mapped, case and whitespace) and `FromExtension` for every new extension.
- `UploadValidator` tests (`[Theory]`) cover:
  - each new format with its own extension and a matching header (accepted);
  - DOCX with an OLE2 header (accepted: encryption is found in the worker);
  - `.docm` (the macro message);
  - DOCX with a `.pdf` name (the extension message);
  - DOC with a ZIP header (the content message);
  - TXT with a NUL in the header (rejected);
  - TXT starting with a UTF-16 BOM (accepted);
  - PDF named `.bin` (still accepted, as today).
- `OfficeFileInspector` tests, with synthetic files built in the test, cover:
  - a valid DOCX, XLSX, PPTX, ODT, ODS and ODP;
  - an OOXML type with an OLE2 header (password message);
  - a macro-enabled main part, and a `vbaProject.bin` entry (macro message);
  - an XLSX declared as DOCX (wrong family);
  - an ODT with a wrong `mimetype`, and an ODF manifest with `encryption-data` (password message);
  - over the entry limit, and over the declared-size limit;
  - `[Content_Types].xml` with a DTD (rejected, not resolved);
  - TXT: UTF-8 without a BOM comes back with a BOM; UTF-16 LE with a BOM comes back as UTF-8 with a BOM; invalid UTF-8, and a NUL, are rejected.
- `ConvertStage` uses the real inspector (registration swapped). A pipeline test shows that an inspector rejection fails the job without calling the converter.
- Client tests: `UploadFileRules` accepts each new extension with the canonical type, and refuses `.docm` with the macro message. `SearchFileTypes` has the new rows.
- **UI live check `ConvertedUploadCheck`** (copy `ThumbnailStripCheck`, register it in `Program.Checks`):
  - Uploads a synthetic 3-page DOCX (page breaks), waits for the upload to finish, and opens it.
  - Expects 3 sheets and 3 thumbnails, and writes a screenshot.
  - Run with `.\docker\ui-live-check.ps1 -Only ConvertedUploadCheck`. Look at the screenshot to see that the pages show the document's text.
  - The DOCX generator is shared from `Scrinium.Ingestion` (or `Scrinium.DocumentGenerator`), as `SyntheticPdf` is.
- INGESTION.md, ARCHITECTURE.md and PLAN.md updated. CONV-1 moves to `docs/HISTORY.md` only when all three steps are done and verified.
- Definition of done passes, including `.\docker\container-tests.ps1`, plus the UI live check.

**Files:** `src/Scrinium.Core/Ingestion/` (`ContentTypes`, `FileSignature`, `UploadValidator`), `src/Scrinium.API/Endpoints/DocumentEndpoints.cs`, `src/Scrinium.Ingestion/Conversion/` (`OfficeFileInspector`, `ConversionLimits`, the `IConversionInputPreparer` implementation), `src/Scrinium.Processing/Program.cs`, `src/Scrinium.Client/Uploads/UploadFileRules.cs`, `src/Scrinium.Client/Api/SearchFileTypes.cs`, `src/Scrinium.Desktop/Storage/AvaloniaFilePicker.cs`, `src/Scrinium.Desktop.LiveCheck/Checks/ConvertedUploadCheck.cs` + `Program.cs`, `INGESTION.md`, `docs/ARCHITECTURE.md`, tests beside each.

**Out of scope:** fonts (CONV-2), Tika (ING-5), downloading the original (ASM-2), CSV, HTML, email, the Solr schema (`content_type` and `file_ext` are already strings, so new values need no schema change).

## Review questions

Recommendations first. Answer by number; "accept all" is fine.

1. **Gotenberg tag.** Pulling the image needs network access, and the tag is a supply-chain choice. **Recommendation:** you name the newest `gotenberg/gotenberg:8.x` tag at the time (or say "newest 8.x" and the agent asks once before pulling). The agent pins it in compose and `ContainerImages`.
2. **Spreadsheet layout.** Options: (a) respect each file's own page setup and print areas, LibreOffice's default (portrait unless the file says otherwise; wide sheets split across pages); (b) `singlePageSheets=true`, one page per sheet (readable for small sheets, microscopic for large ones); (c) always landscape. **Recommendation: (a)**, sending no options. It matches what Excel would print. Revisit after the spike's 3-sheet example, and with real files under CONV-2.
3. **Macros we can't see cheaply.** Detecting VBA inside legacy DOC, XLS and PPT needs an OLE2 (compound file) reader. That means writing one, about 200 lines, or a package that isn't approved (e.g. OpenMcdf). The original is stored and could later be downloaded. **Recommendation:** accept legacy files as they are in CONV-1. Conversion never runs macros (LibreOffice headless, macro security high by default in Gotenberg). Add a `- [ ]` follow-up "Detect VBA in legacy OLE2 Office files before an original can be downloaded", to do before ASM-2 adds the download of an original. For ODF, reject only a `Basic/` folder that holds script files (not an empty library container, which LibreOffice writes into many plain documents).
4. **Password-protected samples for the spike.** DOCX encryption is caught from the header with no sample needed. The legacy DOC and XLS case depends on Gotenberg's 400 wording, which the agent can't produce without Office. **Recommendation:** if you can make a synthetic password-protected `.doc` and `.xls` ("test" password, dummy text) and drop them in the git-ignored `samples/`, the spike uses them. Otherwise those cases get the generic "could not be converted" message, and a follow-up item records it.
5. **Search filter rows.** Options: one row per format (11 new rows), or grouped rows "Word documents" (DOC, DOCX, RTF, ODT), "Spreadsheets" (XLS, XLSX, ODS), "Presentations" (PPT, PPTX, ODP) and "Text" (TXT), each matching several content types. **Recommendation:** grouped, if `SearchFileType` can carry several content types (a small change in the client, no API change: `contentType` already repeats). Otherwise one row per format.
6. **Model for the implementation.** The steps above are sized so that a smaller model (e.g. Sonnet) can do each one from this spec. **Recommendation:** CONV-1a and CONV-1c are mechanical given the spec. CONV-1b (pipeline, transactions, blob cleanup) is the riskiest; use the stronger model there, or review its diff closely.

## Notes

- The earlier prototype dropped Gotenberg for unknown reasons. Watch for: memory use (LibreOffice per conversion), slow cold starts (the first conversion after start can take several seconds; the healthcheck doesn't cover it), and LibreOffice hangs, which `--api-timeout` and `--libreoffice-restart-after` are there for. Record anything seen in the spike.
- A 50 MB spreadsheet can become thousands of pages. The splitter's 2,000-page limit (`RenderLimits`) rejects those after conversion, with its existing message. That is acceptable for CONV-1.
- Gotenberg's ExifTool metadata route is not used here (ING-5 decides).