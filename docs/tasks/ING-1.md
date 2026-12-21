# ING-1: Real splitter and on-request rendering (RENDER-1 folded in)

**PLAN item:** Roadmap §6 "Ingestion", ING-1, with RENDER-1 folded in (the user, 2026-12-21: "I would like to start seeing more of the UI built out into actual screenshots and PDF images"). Decisions D18 and D19 and finding F1 in `docs/ARCHITECTURE_REVIEW.md`. **Status:** done 2026-12-21 (see docs/HISTORY.md); reviewed 2026-12-21: the user accepted every recommendation in "Review questions", asked for ING-1a and ING-1b in one conversation, and for question 7 asked the agent to download a couple of public Medicare/Medicaid PDF forms into `samples/`. PDFsharp 6.2.4 pulls in `System.Security.Cryptography.Pkcs` 8.0.1 (NU1902/NU1903); the user chose to pin `System.Security.Cryptography.Pkcs` 10.0.16 in `Scrinium.Ingestion`, as `Microsoft.Bcl.Cryptography` is pinned in the API.

**Goal:** An uploaded PDF, TIFF, JPEG or PNG gets its real number of pages, and every page gets a real thumbnail and a real single-page PDF viewing copy, rendered from the file in a separate, time-limited process. The desktop then shows the document's actual pages. A rendition that is missing (the preview always, at first) is rendered when someone asks for it and served once it exists.

**Why it is split:** the PLAN line together with RENDER-1 is about 25 files. As with ARCH-3, it is one design built in two steps. (The user asked for both steps in one conversation; the Definition of done is checked once, at the end.)
- **ING-1a:** the real splitter, out of process; thumbnails and page PDFs rendered at upload; previews no longer rendered at upload; the D19 storage measurement; the dev tools upload real PDFs.
- **ING-1b (RENDER-1):** render a missing rendition when it is requested.

## Decisions already made (don't revisit)

- **Development phase: no data migration** (AGENTS.md). After ING-1a, reset the dev stack (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`): sheets stored by the mock point at fake two-page files and two-page renditions. Say so in the task's notes.
- **Libraries (approved 2026-12-20):** `PDFtoImage` (PDFium) renders PDF pages to bitmaps; `PDFsharp` cuts pages out and wraps image frames losslessly; `SkiaSharp` decodes and encodes JPEG/PNG and scales bitmaps; `BitMiracle.LibTiff.NET` reads TIFF. Pin each version, and add their notices (and PDFium's) to `third-party/`. Never referenced by the API.
- **Renditions stay keyed by page** (`RenditionKeys.For(sourceFileId, sourceIndex, kind)`). They are a cache, and the source file stays the original.
- **Previews are rendered when requested, not at upload (D18).** Thumbnails and page PDFs are rendered at upload.
- **Formats stay PDF, TIFF, JPEG and PNG.** Office formats are CONV-1. BMP, GIF, WebP and HEIC are not part of this item (a later item on the image path).
- **Page text is not extracted here.** Real text comes from Tika (ING-5) and OCR (ING-3). The real splitter returns `Text = null`, so no `PageTexts` rows are written, and a search finds a new upload by its file name and metadata only, not by words on its pages.
- **Uploads that look valid but can't be rendered are rejected, not retried:** corrupt or truncated files, password-protected PDFs, too many pages, images that are too large. The job fails with a clear reason (`IngestionRejectedException`), which the client already shows.

## Design

### Where rendering runs (F1: out of process)

- The rendering code lives in `src/Scrinium.Ingestion` (the library only the processing worker uses since ARCH-3), in place of `MockDocumentSplitter`. The packages are added there and to no other production project.
- The processing worker gets a second command, `Scrinium.Processing render <request.json> <output-dir>`, parsed the way `WorkerCommand` parses the Worker's `rebuild-search-index`. It reads the source file named in the request, renders, writes the output files and a `manifest.json` into the output directory, and exits. So the processing worker's executable is also the renderer: no new deployable, and the packages stay inside the processing worker.
- `OutOfProcessDocumentSplitter : IDocumentSplitter` (registered in the processing worker instead of `MockDocumentSplitter`) does this:
  1. Writes the source file into a new temp directory.
  2. Starts the child process through a small boundary interface `IRenderProcessRunner`, so tests don't start processes.
  3. Waits up to `Processing:Render:Timeout` (default 2 minutes), and kills the process tree when the time is up.
  4. Reads the manifest and returns `PageRenditions` whose `Open*Async` open the output files.
  5. Deletes the temp directory when the stage is done with the renditions.
- **Exit codes:**
  - 0: rendered.
  - 3: rejected. The manifest carries the reason, and the splitter throws `IngestionRejectedException` with it.
  - Anything else, a crash, or a timeout: an ordinary exception, so the stage is retried as today and fails after 5 attempts.
- **A crash in PDFium kills only the child,** never the processing worker. Memory limits on the child (Windows job objects, Linux cgroups) are left to a follow-up item. The timeout is the limit for now.
- **`IDocumentSplitter` and `PageRenditions` change:**
  - `PageRenditions.OpenPreviewAsync` becomes optional (null at upload).
  - A splitter can be asked for specific pages and kinds: `RenderRequest(SourceIndexes?, Kinds)`. ING-1b uses this to render one preview.
  - `SplitStage` skips a kind that wasn't rendered.

### What gets rendered

| Kind | When | Size | Format |
|---|---|---|---|
| Thumbnail | at upload | longer side 320 px, keeping the page's aspect ratio (sharp at 2× in the 150 px strip) | JPEG, quality 80, `.jpg` |
| Page (viewing copy) | at upload | the page itself | single-page PDF |
| Preview | on request (ING-1b) | longer side 1600 px | JPEG, quality 85, `.jpg` |

- **PDF:**
  - PDFium counts and renders the pages.
  - PDFsharp imports page *i* into a new document, which is the page PDF (vector, keeps the text layer).
  - Pages are rendered on white, with annotations, at the page's displayed rotation.
- **JPEG:**
  - One page.
  - The page PDF embeds the JPEG bytes as they are (DCT passthrough, no re-encode).
  - The page size comes from the file's DPI, or 96 DPI when it has none.
  - EXIF orientation is applied to the thumbnail and to the page.
- **PNG:** one page, wrapped losslessly (Flate). Transparency is flattened onto white for the thumbnail only.
- **TIFF:**
  - One page per frame (directory).
  - Each frame is decoded by LibTiff and wrapped losslessly.
  - A black-and-white (1-bit) frame stays 1-bit in the page PDF, so a scanned fax page doesn't become a large RGB image.
- **Limits** (constants in one place, each with a test), each rejected with its own message:

  | Limit | Value |
  |---|---|
  | Pages or frames per file | 2,000 |
  | Pixels per image frame | 150 million |
  | Longest side of an image frame | 30,000 px |

  Plus: password-protected PDFs, and files PDFium or LibTiff can't open.

### Dev tools upload real files

The mock accepted anything that started with `%PDF`. The real splitter rejects those files, so the three tools that upload fake PDFs switch to small, valid, obviously synthetic PDFs:
- `docker/e2e-smoke.ps1`
- `src/Scrinium.Desktop.LiveCheck/LiveUpload.cs`
- `src/Scrinium.DocumentGenerator`

They get the PDFs from `SyntheticPdf.CreateDocument(pages)`, a new hand-written multi-page builder next to `SyntheticPdf.CreatePage`, with no package. Each page gets a different background color and a large page number, so screenshots show that the pages differ. The smoke test gets its file from a new `Scrinium.DocumentGenerator sample-pdf <path> <run-id>` command. The run id stays in the content, so every run stores a new source file.

### D19: measure before committing to page PDFs

ING-1a includes a measurement, `docs/benchmarks/ING-1.md`. For each sample file it records:
- the original's size
- the sum of its page PDFs
- the ratio of the two
- the render time per page

The samples:
- **Generated:** a 50-page text PDF with one embedded font; a 20-page PDF that repeats one large image on every page; a 10-frame bilevel TIFF.
- **Real:** public, non-personal PDFs in a git-ignored `samples/` folder: blank Medicare/Medicaid forms from cms.gov, downloaded by the agent at the user's request. Never patient data.

**Decision rule:** if a typical file's page PDFs are more than 3× its size, stop after the measurement and ask the user. The fallback is to serve page ranges of the original instead of page copies (D19's third option). Otherwise keep page PDFs. Page PDFs already rewrite each page's resources through PDFsharp's import. Deduplicating shared fonts and images across pages is not part of this item.

### ING-1b: render on request (RENDER-1)

- **New table `RenditionRequests`:**
  - Columns: `SourceFileId`, `SourceIndex`, `Kind`, `RequestedAt`, `LeaseOwner`, `LeaseUntil`, `Attempts`, `NotBefore`, `FailedAt`, `LastError`.
  - Unique key: (`SourceFileId`, `SourceIndex`, `Kind`). FK to `SourceFiles` with cascade.
  - EF migration.
- **Insert trigger** `RenditionRequests_Notify` on channel `scrinium_rendering`.
- **The processing worker** listens on that channel too, besides `scrinium_ingestion`, and polls as the fallback. A `RenditionRequestProcessor` works like this:
  - It claims requests the way ingestion jobs are claimed (`SKIP LOCKED`, lease, backoff, 5 attempts).
  - It groups the claimed requests by source file, and renders only the requested pages and kinds through the same child process.
  - It stores them under `RenditionKeys`, then deletes the requests.
  - After the last attempt the row keeps `FailedAt`, so nothing asks for it again and again.
- **API, `GET /api/sheets/{id}/renditions/{kind}`.** The ACL check is unchanged. When the blob is missing:
  - The source file is `Ready` and `SourceIndex < PageCount`, and there is no failed request: add the request (`ON CONFLICT DO NOTHING`), then answer **503** with `Retry-After: 2` and the detail "The rendition is being rendered."
  - A failed request, or a file that isn't ready: **404**, as today ("The rendition is not available.").
  - No rendering code enters the API. It only writes a row.
- **Client (`ScriniumApiClient.GetRenditionAsync`):** on 503 with `Retry-After`, wait (`TimeProvider`) and ask again, for up to 15 s in all. Then it shows the existing "not available" message. Cancellation stops the waiting.

## Steps

### ING-1a: real splitter, out of process

**Done when:**
- **PDF upload, real pages.** Uploading a 3-page synthetic PDF through the API gives a bundle with 3 sheets. Each page's thumbnail is a JPEG of its own page (a different color per page), and each page PDF has exactly one page. Covered by:
  - a new unit test of the splitter's rendering code on generated PDFs (page count, JPEG signature, thumbnail size, one page per page PDF)
  - `IngestionPipelineTests` with a fake `IRenderProcessRunner`
- **TIFF, JPEG and PNG.** A multi-frame TIFF gives one page per frame, with a 1-bit frame staying 1-bit. A JPEG's page PDF holds the original JPEG bytes unchanged. A PNG's page PDF is lossless. Tests generate their inputs (Skia, LibTiff, PDFsharp); no binary fixtures are checked in unless generating one is impossible.
- **Rejections.** Each limit and each unreadable input is rejected with its own message: corrupt PDF, truncated file, password-protected PDF, too many pages, oversized image. Theory tests cover them. A rejection fails the job at once, without retries (pipeline test).
- **Process failures.** A child that times out is killed and the stage is retried. A child exiting with an unknown code is retried. Exit code 3 is a rejection. Covered by `OutOfProcessDocumentSplitterTests` with a fake runner and `FakeTimeProvider`.
- **The `render` command** writes the manifest and the files, and exits 0, 3, or 1 (bad arguments). Its argument parsing has a test like `WorkerCommandTests`. Running it for real on a generated PDF is a test that starts the built executable, in the processing worker's test project or the existing ingestion tests, whichever references it.
- **Previews.** `SplitStage` stores no preview at upload (test). `PageRenditions` with a null preview is accepted.
- **Dev tools.** `SyntheticPdf.CreateDocument` makes a valid multi-page PDF that PDFium opens with the right page count (test). The smoke test, the live check's upload and the document generator upload it.
- **Live check.** A new check `real-pages` (copy `ThumbnailStripCheck.cs`) uploads the 3-page PDF. It checks that the thumbnail strip shows 3 thumbnails whose pixels differ from each other and from the mock's solid colors (`PixelProbe`), and saves a screenshot. All live checks pass, and the agent looks at the screenshots.
- **D19.** `docs/benchmarks/ING-1.md` is written. If its rule says stop, the agent stops after the measurement and asks the user before going on.
- **Not registered any more:** `MockDocumentSplitter` (see review question 3 on deleting it). `INGESTION.md` §1, §5 and §8 and `docs/ARCHITECTURE.md` (the D18 and D19 rows, the renditions row) describe the real splitter.
- **Container tests pass.** The Split stage writes real blobs to SeaweedFS, which today's tests cover. Add one container test that runs the Split stage with the real splitter against SeaweedFS for a generated PDF.
- `docker/e2e-smoke.ps1` passes against the reset dev stack. The Definition of done in AGENTS.md passes.

**Files (about 15):**
- `src/Scrinium.Ingestion/Rendering/` (new: `PdfPageRenderer`, `ImagePageRenderer`, `TiffPageRenderer`, `RenderLimits`, `RenderManifest`, `SyntheticPdf.CreateDocument`)
- `src/Scrinium.Ingestion/OutOfProcessDocumentSplitter.cs`, `IRenderProcessRunner.cs`
- `src/Scrinium.Core/Interfaces/IDocumentSplitter.cs`, `PageRenditions.cs`
- `src/Scrinium.Infrastructure/Services/Processing/SplitStage.cs`
- `src/Scrinium.Processing/Program.cs` and a new `ProcessingCommand.cs`
- `appsettings.json` (`Processing:Render:Timeout`)
- the dev tools listed above
- `src/Scrinium.Desktop.LiveCheck/Checks/RealPagesCheck.cs`
- the tests in `tests/Scrinium.Ingestion.Tests/` and `tests/Scrinium.Containers.Tests/`
- `third-party/`, docs

Copy: `SplitStage` tests from `IngestionPipelineTests`; command parsing from `WorkerCommand`; the live check from `ThumbnailStripCheck`.

### ING-1b: render on request (RENDER-1)

**Done when:**
- **Missing preview.** A missing preview of a ready page gets 503 with `Retry-After`, and exactly one `RenditionRequests` row however often it is asked for (API test, plus a container test of `ON CONFLICT` on PostgreSQL).
- **Rendering the request.** The processing worker renders the request and deletes the row. The next request gets 200 with a JPEG (pipeline-style test with a fake runner; container test of the claim SQL and the NOTIFY trigger, copied from `OutboxClaimTests`).
- **Other missing renditions.** A deleted thumbnail or page PDF is rendered again the same way (test).
- **Failures.** A request that fails 5 times keeps `FailedAt`. The API then answers 404 and adds no new row (tests).
- **Not ready.** A page whose file isn't ready, or a `SourceIndex` beyond `PageCount`: 404, and no row (tests).
- **Client.** It retries on 503 and returns the rendition once it exists. It gives up after 15 s with the "not available" message, and stops on cancellation (`ScriniumApiClientTests` with `FakeTimeProvider` and `RecordingHttpMessageHandler`).
- **Live.** A live check (or `e2e-smoke.ps1`) deletes a thumbnail blob of its own upload, opens the document, and sees the thumbnail come back.
- **Container tests and the Definition of done pass.** `INGESTION.md` §5 and `docs/ARCHITECTURE.md` describe rendering on request.

**Files (about 10):**
- `RenditionRequest` model, repository and EF configuration, plus the migration
- `RenditionRequestProcessor` in `Services/Processing/`
- the processing worker's listener and registration
- `BundleReader.OpenRenditionAsync` (a new `RenditionResult.Rendering` case) and `BundleEndpoints`
- `ScriniumApiClient`
- the tests, docs

Copy: `IngestionJobRepository` for the claim; `OutboxClaimTests` for the container test.

## Out of scope

- Text extraction (ING-5), OCR (ING-3), office formats (CONV-1, CONV-2).
- New image types (BMP, GIF, WebP, HEIC).
- Memory limits on the render process (follow-up item).
- Sharing fonts and images between page PDFs.
- Bundle PDF assembly (ASM-2).
- Signed URLs (STOR-2).
- Any UI that shows previews. No client uses the preview rendition yet, and this item only makes it available.
- No packages beyond the four approved libraries and their natives.

## Review questions

Each has a recommendation. Say which you accept or change.

1. **Out of process as a `render` command of the processing worker** (above), instead of a separate renderer project, or rendering inside the processing worker with only a timeout. **Recommendation:** the command. It meets F1 (a PDFium crash or hang never takes down the worker), adds no deployable, and keeps the packages inside the processing worker as approved. The cost is about 50 to 100 ms of process start per document.
2. **The packages go in `Scrinium.Ingestion`** (the library only the processing worker references), not in the `Scrinium.Processing` project itself. Tests can then call the rendering code in process. `tests/Scrinium.Containers.Tests` references `Scrinium.Ingestion` too, which is a test project. **Recommendation:** accept. It is the processing worker's own code, just in its library.
3. **Delete `MockDocumentSplitter`** and its tests (`MockDocumentSplitterTests.cs`), and `SyntheticPng` if nothing else uses it, once nothing registers them. AGENTS.md asks before deleting files. **Recommendation:** delete them in ING-1a. Keeping a mock that no host uses only costs upkeep, and tests use the fake runner instead.
4. **Thumbnails as JPEG** (320 px longer side, quality 80) instead of PNG as the mock made them. **Recommendation:** JPEG. Scanned pages are photographic, and at this size a JPEG is about 5 to 10 times smaller than a PNG. Text pages look fine at 2× the size they're shown at.
5. **The D19 threshold:** stop and ask when a typical file's page PDFs exceed 3× the original. **Recommendation:** 3×. Your call if storage matters more or less than that to you.
6. **503 with `Retry-After` for "being rendered"** instead of 202 or a long-held request. **Recommendation:** 503. It is the standard "try again shortly" answer for a GET, needs no new client model, and keeps API threads free. The client already treats 404 as "not available".
7. **Sample files for D19:** may you put a few public, non-personal PDFs (for example a government form, a scanned public-domain book chapter, a slide deck exported to PDF) into `samples/` (git-ignored)? Without them the measurement uses only generated files, and its result is weaker.