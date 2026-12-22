# ING-3: OCR in the ingestion pipeline, and `text_source`

**PLAN item:** Roadmap §0 "Ingestion intelligence", ING-3 (reprioritized with the user 2026-12-21, ahead of SEC-1/SEC-2); decision row "OCR: Tesseract through Tika" in `docs/ARCHITECTURE.md`. Needs ARCH-3, ING-5 and OPS-6 (all done). **Status:** approved 2026-12-21 (the user accepted every recommendation in "Review questions"). **ING-3a done 2026-12-21**; the spike is done (`docs/benchmarks/ING-3.md`) and its corrections are written into this spec (marked *spike:*). **ING-3b done 2026-12-21**; where the build differs from the design below, see "As built (ING-3b)" at the end.

**Goal:** Every page that has no usable text layer (an image page, a scanned PDF page, a PDF whose text couldn't be read or didn't line up with its pages) gets its text from Tesseract through Tika before its sheets are attached, so search finds scanned documents. Every page text records where it came from (`text_layer` or `ocr`), and Solr indexes it as `text_source`.

**Why it is split:** about 15 files. One design in two steps, one conversation each unless the user says otherwise. Each step ends with the Definition of done.
- **ING-3a: spike and the OCR client.** Measure OCR speed and quality on the `apache/tika:4.3.0-full` image (Tesseract 5.5.0). Settle how OCR is switched on for OCR requests only (Tika 4.x has no per-request headers). Add the server config for it, a typed client behind a new `IPageOcr` interface, and container tests against the real Tika. Nothing in the pipeline calls the client yet.
- **ING-3b: the pipeline and `text_source`.** A new `Ocr` stage between Extract and Attach, the `Source` column on `PageTexts` (with its EF migration), the `text_source` Solr field, docs, and a UI live check that finds a scanned upload by a word on its page.

## Decisions already made (don't revisit)

- **Engine: Tesseract through Tika** (the user, 2026-12-20). The `-full` image already carries it (OPS-6: Tesseract 5.5.0, language packs `deu eng fra ita jpn osd spa`). No .NET OCR package, no second OCR service, no new image.
- **Runs in the processing worker**, through the same `tika` container and the same pinned tag, never in the API or the Worker.
- **Only pages without usable text are OCR'd.** A page whose text layer ING-5 already stored is left alone (the threshold for "nearly empty" is review question 3).
- **`text_source`** is the field SEARCH-2 reserved. Two values: `text_layer` and `ocr`.
- **The ING-5 requests don't change.** `/meta` and `/tika/xml` still run with OCR off and embedded files skipped, so a text PDF never pays for OCR.
- **Page texts stay keyed by page** (`SourceFileId`, `SourceIndex`), never by sheet; a re-upload of the same file reuses them, OCR included.
- **Resilience:** `AddScriniumResilience` with its own section `Http:Resilience:Ocr`; each request is sent once (`HttpResilience.DisableRetry`), like the extractor; the stage's own retry is enough.
- **Development phase: no data migration** (AGENTS.md). Generate the EF migration for the new column, reset the dev stack, and say so in the notes.

## Design

### Spike (ING-3a, first)

Write the results to `docs/benchmarks/ING-3.md` in the shape of `docs/benchmarks/ING-5.md`: setup, a results table, then "What this settles". Run Tika with the config planned for `docker-compose.yml`.

**1. Switching OCR on per request.** The server config turns OCR off for every request (`parse-context.text-recognizers.enabled = false`, OPS-6). Find the 4.x way to turn it on for OCR requests only, without opening it for the ING-5 routes. In order of preference:
   1. a named preset or parse-context in `tika-config.json` that the client selects by route (`PUT preset/{name}/...` or similar), with OCR on and nothing sent by the client but the file;
   2. `allowPerRequestConfig` with a JSON parse-context sent with the request (the server must still refuse anything beyond the OCR settings the client sends; check what else a request could change, e.g. timeouts or parsers);
   3. neither works: **stop and ask**. Don't add a second Tika container without the user (it costs another pool of 1 GB children).

   Check that the `meta`, `tika` and `version` routes still answer with OCR off after the change (the existing `TikaConfigTests` and `TikaExtractionTests.ExtractPageTextsAsync_PageThatIsAPictureOfText_ReturnsAnEmptyTextBecauseOcrIsOff` must pass unchanged), and that any new route is the only one added to `server.endpoints`.

**2. What is sent for a page.** Compare, on the same pages:
   - **A (recommended):** the page's own single-page PDF, which Split already stored for every page (`RenditionKind.Page`; an image page is the image wrapped losslessly), with the PDF parser's OCR strategy set to OCR only (`ocrStrategy` `ocr_only` or its 4.x name) at Tika's `ocrDPI` (300 and 200).
   - **B:** for image originals only, the original JPEG or PNG (or one TIFF frame) sent to Tika's image OCR directly.
   - **C:** a PNG rendered from the page by our own PDFium child process at 300 DPI, sent to Tika's image OCR.

   A is one path for every format, and the page lines up by construction (one request, one page). Pick B or C only if A is clearly worse (word accuracy or time); then write down why.

**3. Speed and quality.** For each case: time per page (first request after start and warm), CPU use while it runs, whether 4 children OCRing at once slow each other down, and word accuracy against the known text. Cases:
   - synthetic scans with known text, made from `SyntheticPdf` pages rendered to images: 300 DPI grey, 200 DPI, a 1-bit 200 DPI TIFF (fax-like), with mild noise and a 1–2° skew;
   - a page rotated 90° and 180° (does `osd` with Tika's rotation option fix it, and what does it cost per page?);
   - a photo-like JPEG of a page (lower contrast);
   - a German page with umlauts and an English page, each with `eng` and with `eng+deu` (speed and accuracy, review question 4);
   - a blank page and a page that is only a picture (no text): what comes back, how long it takes;
   - the six CMS PDFs in `samples/` rendered to images (real layouts, forms and tables);
   - if the user can provide a few real scans with no personal data, add them to `samples/` (git-ignored) and include them.

   Record the per-page time limit to use: Tika's `totalTaskTimeoutMillis` (60 s today) must stay above the slowest page seen, with margin, and below the client's timeout.

**4. The "nearly empty" threshold** (review question 3). Count the letters and digits in the text layer of the CMS PDFs' pages and of scanned PDFs that carry a stamp or a page number in a text layer (make one with PDFsharp: a scanned image plus "Page 1" as text). Propose the threshold from these counts.

*Spike results* (`docs/benchmarks/ING-3.md`): a preset (item 1.1) works; `allowPerRequestConfig` stays off (`/tika/config/*` answers 403). Option A. 300 DPI. 0.4–1.9 s per page, word accuracy 1.000 on synthetic scans and 0.955–0.998 on real forms. `eng+deu` (about 20% slower, reads German). Rotation needs nothing: the default page segmentation mode already reads 90° and 180° pages. Threshold 20 letters and digits.

The spike **confirms or corrects** the design below. Write every change into this spec and the benchmark doc before ING-3a's code (marked *spike:*, as in ING-5). If a finding contradicts a decision above, stop and ask.

### Tika config (ING-3a)

`docker/tika/tika-config.json` gets what the spike settles in item 1, and nothing else changes for the other routes. *Spike:* a top-level `"presets": {"ocr": {"text-recognizers": {"enabled": true}, "pages": {"text": "OCR", "render": {"dpi": 300}}, "tesseract-ocr-parser": {"language": "eng+deu"}}}`. The preset is laid over `parse-context`, so the task timeout and the skipped attachments still apply. `server.endpoints` is unchanged (the preset routes belong to `tika`). `TikaFixture` mounts the same file, so the container tests run the dev stack's config. `docker/README.md` "Tika (extraction)" gains the OCR route and its settings, and the RAM/CPU note (Tesseract uses several cores per page).

### The client (ING-3a)

**`IPageOcr`** (new, `src/Scrinium.Core/Interfaces/`), one role:

```csharp
/// <summary>Reads the text of one page by OCR (ING-3).</summary>
Task<string?> RecognizeAsync(Stream page, CancellationToken ct = default);
```

`page` is the single-page PDF (or what the spike picks). It returns the page's text, whitespace tidied like `TikaPageTextReader` does (runs of spaces collapse, lines kept, empty lines dropped, trimmed, control characters removed), `""` when OCR found no text, or `null` when Tika can't parse the input.

**`TikaOcr`** (new, `src/Scrinium.Infrastructure/Extraction/Tika/TikaOcr.cs`), a typed `HttpClient`. Copy `TikaExtractor`'s request and answer handling (it may share a small internal helper with it rather than copying `SendAsync`/`ReadAnswerAsync`). It calls the OCR route from the spike (*spike:* `PUT tika/preset/ocr/xml`, `TikaOcr.OcrPath`) with `Accept: text/xml` and `Content-Type: application/pdf`, and reads the answer with `TikaPageTextReader.ReadPdf` (*spike:* the text sits in a `div class="ocr"` inside the page div, which the reader already reads): exactly one page div is expected; more than one, or none, is an `ExtractionFailedException`. Errors as `TikaExtractor`:

| Tika answers | `TikaOcr` does | The Ocr stage then |
|---|---|---|
| 200, one page | returns the text (maybe `""`) | stores it with source `ocr` |
| 422, or a 200 that isn't read as a PDF | returns `null` and logs | stores `""` with source `ocr` for that page (tried; never tried again) and logs a warning |
| another 4xx, malformed XML, not exactly one page | throws `ExtractionFailedException` | same as 422 |
| *spike:* 404 (the preset is missing: a deployment error, not the page's fault) | throws `HttpRequestException` (status 404) | fails the stage, which is retried and then fails the job visibly |
| 5xx (a parse timeout is a 503), timeout, connection refused | throws `HttpRequestException` / `TimeoutRejectedException` | fails the stage, which is retried (pages done so far stay done, see below) |

Timeouts: `HttpResilience.OcrSection = "Http:Resilience:Ocr"`, with `OcrTotalTimeout` and `OcrAttemptTimeout` above Tika's task timeout (90 s if it stays 60 s).

Registration in `src/Scrinium.Processing/Program.cs`: a typed client `TikaOcr` on `Extraction:Tika:BaseUrl` (the same container), resolved as `IPageOcr`.

### Which pages, and which text wins (ING-3b)

`src/Scrinium.Core/Ingestion/OcrPagePlanner.cs`, pure and static, tested directly (copy `UploadValidator`'s test style):

- `PagesToRecognize(int pageCount, IReadOnlyList<PageText> stored, int minTextLayerChars)` returns the 0-based page indexes to OCR, in order: every page with **no row** (an image page; a PDF whose text Tika couldn't read or whose page count differed), and every page whose row has source `text_layer` and fewer than `minTextLayerChars` letters and digits (review question 3). A page with source `ocr` is never returned, so a retried or resumed stage skips the pages it already did.
- `Choose(PageText? textLayer, string ocrText)` returns the text to store: the OCR text with source `ocr`, unless the text layer has at least as many letters and digits, in which case the text layer stays (with source `text_layer`). So a scan with a "Page 1" stamp gets its OCR text, and a sparse page whose OCR is worse keeps its text layer (review question 3).

### `text_source` in the database (ING-3b)

- `PageText` gains `Source` (`PageTextSource`, new enum in `src/Scrinium.Core/Models/`: `TextLayer`, `Ocr`), required. `PageText.Create` takes it. The Extract stage writes `TextLayer`.
- EF mapping: stored as a short string (`text_layer`, `ocr`) or a `smallint`, whichever the other enums in `ScriniumDbContext` use. Generate the migration (`dotnet ef migrations add PageTextSource`); `MigrationTests` must still pass.
- `ISourceFileRepository` gains what the stage needs: `GetPageTextsAsync(sourceFileId, ct)` and `UpsertPageTextsAsync(sourceFileId, texts, ct)` (insert or replace the given pages only, unlike `ReplacePageTextsAsync`, which replaces all). Copy `OutboxRepository`'s style and its SQLite test.
- `Sheet` / `SheetIndexEntry` carry the source next to `PageText` (`SheetRepository` loads both).

### The Ocr stage (ING-3b)

`IngestionStage` gets **`Ocr` between `Extract` and `Attach`**: `IngestionStages.Next(Extract)` is `Ocr`, `Next(Ocr)` is `Attach`. A job that reuses a file still starts at Attach. (Why before Attach, not after: review question 1.)

`src/Scrinium.Infrastructure/Services/Processing/OcrStage.cs` (copy `ExtractStage`'s shape):

1. Load the pages file (`PagesFile`), its stored page texts, and `OcrPagePlanner.PagesToRecognize(PageCount, stored, MinTextLayerChars)`.
2. For each page in order: read its page PDF from storage (`RenditionKeys.For(file, index, RenditionKind.Page)`); if the blob is missing (renditions are a cache), render it again through the same child process as `RenditionRequestProcessor`. Call `IPageOcr.RecognizeAsync`, then `OcrPagePlanner.Choose`.
3. **Batches, so a long scan never outlives its lease.** After each page, when the time since the batch began passes `Processing:Ocr:BatchDuration` (default: a third of `LeaseDuration`, so 3 min 20 s) or all pages are done, commit in one transaction: `UpsertPageTextsAsync` for the batch's pages and `AdvanceAsync(job, worker, Ocr, lease)` (it renews the lease and resets the attempt count, which is right: the job made progress). If pages remain, the stage returns `StageOutcome.Advanced` with the job still at `Ocr`, and the pipeline runs `Ocr` again; it picks up where it stopped because done pages now have source `ocr`. Time comes from `TimeProvider`.
4. When no page remains (or none was needed, e.g. a text PDF): in one transaction, mark the original and its conversion `Ready` (moved here from `ExtractStage`, so a job that reuses the file waits until its OCR text exists), and advance to `Attach`.
5. A 5xx, timeout or unreachable Tika throws, and the pipeline retries the stage with the job's backoff, as for Extract. The pages committed in earlier batches stay.

`ExtractStage` stops marking files `Ready` and advances to `Ocr`. Its other behavior is unchanged.

Settings: `ProcessingOptions` gains `Ocr` (`OcrOptions`: `MinTextLayerChars`, *spike:* default 20; `BatchDuration`). The OCR language is set in the Tika config, not here (review question 4).

### Search (ING-3b)

- `SolrSchema.RequiredFields` gains `text_source` (`string`, single-valued). `SolrSheetDocument.From` sets it whenever `page_text` is set; a sheet without page text gets neither.
- No query change: OCR text is searched and highlighted through `page_text` like any page text. A `textSource` filter and a facet are out of scope (they come with the filter UI, UI-9).
- Re-indexing old documents: not needed (development phase; the dev stack is reset).

### Docs (ING-3b)

`INGESTION.md` §1 (the stage list: Ocr between Extract and Attach; `Ready` moves to Ocr), §7 (OCR is no longer "planned"), §8 (`PageTexts.Source`, which rows OCR fills, `text_source` in the sheet document's field list); `docs/ARCHITECTURE.md` (the OCR line "planned" → done; the Page text glossary row; the Stage row); `docker/README.md` (the OCR route); `third-party/README.md` (Tesseract and its language data are in the Tika image already; check that their notices are listed, add them if not).

## Done when

**ING-3a:**
- `docs/benchmarks/ING-3.md` holds the spike's results; this spec is updated where they differ.
- `tika-config.json` switches OCR on only for the OCR route or preset; the ING-5 routes still have OCR off (`TikaConfigTests` and `TikaExtractionTests` pass unchanged).
- `TikaOcrTests` (fake handler, copy `TikaExtractorTests`/`FakeTika`): the request (method, path, `Accept`, `Content-Type`, no file name), a one-page answer → its tidied text, an empty page → `""`, two page divs → `ExtractionFailedException`, a 422 → `null`, a 415 → `ExtractionFailedException`, a 500 and a 503 → `HttpRequestException`.
- `HttpResilienceTests` covers the OCR section's timeouts.
- Container tests (`TikaOcrTests` in `tests/Scrinium.Containers.Tests`, real Tika): the page PDF of a synthetic scan → text that contains its known line; a blank scanned page → `""`; the existing picture-of-text page through `/tika/xml` still → `""` (OCR stays off there); a rotated page → its known line (*spike:* rotation needs no setting, so this guards the default).
- Definition of done passes, including `.\docker\container-tests.ps1`.

**ING-3b:**
- `OcrPagePlannerTests`: no rows → every page; a `text_layer` row at, below and above the threshold; an `ocr` row never returned; `pageCount` 0; `Choose` both ways and on a tie.
- `IngestionPipelineTests` / `ConversionPipelineTests` (SQLite, Moq `IPageOcr`): a JPEG upload stores OCR text with source `ocr`; a text PDF calls OCR for no page and stores `text_layer`; a PDF with one scanned page OCRs only that page; a page-count mismatch OCRs every page; `null` from OCR stores `""`/`ocr` and the upload succeeds; a 5xx retries the stage; a long scan commits in batches (`FakeTimeProvider`) and a restart after a batch OCRs only the remaining pages; a job reusing the file waits at Attach until Ocr has marked the file `Ready`.
- Repository tests for `GetPageTextsAsync` and `UpsertPageTextsAsync` (SQLite), and `MigrationTests` / `RepositoryTests` (container) with the new column.
- `SolrSheetDocumentTests`: `text_source` set with page text, absent without; `SolrSchemaTests` lists the field. A container search test finds an OCR'd sheet by a word of its text and reads `text_source` = `ocr`.
- `DocumentIngestionTests` (container) still pass with the new stage.
- UI live check `OcrSearchCheck`: uploads a fresh synthetic scan (an image of a page with a unique word, as PNG or JPEG), waits for it to be indexed, searches for the word in `MainWindow`, sees one hit with a snippet that contains the word. Screenshots looked at. The existing `page-text-search` and `result-row` checks still pass.
- Docs updated as listed above. The dev stack is reset (`down.ps1 -Volumes`, `up.ps1`); say so in the notes.
- Definition of done passes, including `.\docker\container-tests.ps1`.

## Files

ING-3a:
- `docker/tika/tika-config.json`, `docker/README.md`
- `src/Scrinium.Core/Interfaces/IPageOcr.cs` (new)
- `src/Scrinium.Infrastructure/Extraction/Tika/TikaOcr.cs` (new), `TikaExtractor.cs` (only if a shared helper is pulled out)
- `src/Scrinium.Infrastructure/Http/HttpResilience.cs`
- `tests/Scrinium.Infrastructure.Tests/TikaOcrTests.cs` (new), `FakeTika.cs`, `HttpResilienceTests.cs`
- `tests/Scrinium.Containers.Tests/TikaOcrTests.cs` (new), a synthetic scan helper (new, e.g. `SyntheticScans.cs`), `TikaConfigTests.cs` if the config's shape changes
- `docs/benchmarks/ING-3.md` (new)

ING-3b:
- `src/Scrinium.Core/Models/IngestionStage.cs`, `PageText.cs`, `PageTextSource.cs` (new); `src/Scrinium.Core/Ingestion/IngestionStages.cs`, `OcrPagePlanner.cs` (new); `src/Scrinium.Core/Interfaces/ISourceFileRepository.cs`
- `src/Scrinium.Infrastructure/Services/Processing/OcrStage.cs` (new), `ExtractStage.cs`, `IngestionPipeline.cs`, `ProcessingOptions.cs`, `OcrOptions.cs` (new)
- `src/Scrinium.Infrastructure/Persistence/` (`ScriniumDbContext.cs`, `SourceFileRepository.cs`, `SheetRepository.cs`, the new migration)
- `src/Scrinium.Infrastructure/Search/Solr/SolrSchema.cs`, `SolrSheetDocument.cs`, and the sheet index entry
- `src/Scrinium.Processing/Program.cs`, `appsettings.json`
- `tests/Scrinium.Core.Tests/OcrPagePlannerTests.cs` (new), `tests/Scrinium.Ingestion.Tests/` (pipeline, harness, repository), `tests/Scrinium.Infrastructure.Tests/SolrSheetDocumentTests.cs`, `SolrSchemaTests.cs`, `tests/Scrinium.Containers.Tests/` (search, ingestion, migration)
- `src/Scrinium.Desktop.LiveCheck/Checks/OcrSearchCheck.cs` (new), `Program.Checks`
- `INGESTION.md`, `docs/ARCHITECTURE.md`, `third-party/README.md`

## Out of scope

- Per-document language detection and per-language text fields (SEARCH-5). One OCR language setting for every page.
- A garbled text layer (fonts without a Unicode map, so the text is nonsense but not empty). Add a `- [ ]` follow-up in `PLAN.md`: Tika reports `pdf:unmapped-unicode-chars-per-page`, which could send such pages to OCR too.
- Image preprocessing beyond what Tika and Tesseract offer (deskew, despeckle, binarization of our own).
- OCR of Office originals, of embedded images in a text PDF page that also has a text layer above the threshold, and of attachments.
- Word positions or a searchable-PDF (hOCR, a text layer written into the page PDF). The viewer keeps showing the page as it is.
- A `textSource` search filter or facet, and any UI beyond the live check.
- Limits on OCR work per file (e.g. a page cap for very long scans) and fair scheduling between a long scan and small uploads. Add a `- [ ]` follow-up in `PLAN.md` with the spike's per-page time, so it can be sized against STOR-3's 2 GB uploads.
- Re-OCR of stored files after a settings change (e.g. a new language).

## Review questions

Recommendations first; the user's answer replaces them.

1. **OCR before or after Attach.** Recommended: **before**, as a stage between Extract and Attach. Sheets appear once, with their text, and nothing needs re-indexing; a job reusing the file waits for it as it waits for Split today. The cost: a scanned upload stays `Processing` (and invisible in search) until every page is read, e.g. about 2–5 s per page (the spike measures it), so minutes for a long scan. Alternative: **after** Attach, so the sheets are searchable by file name and metadata at once, and OCR then re-indexes every sheet that points at the file (including other bundles' sheets from re-uploads). That needs a "page texts changed" outbox event and a different meaning of `Ready` for the upload.
2. **What to send.** Recommended: the stored single-page PDF of each page (option A), one request per page, OCR only, at the spike's DPI. Alternatives B and C only if the spike shows A is clearly worse.
3. **"Nearly empty" text layer, and which text wins.** Recommended: OCR a PDF page whose text layer has fewer letters and digits than `Processing:Ocr:MinTextLayerChars` (the spike proposes the number, likely 10 to 30), and keep whichever of the two texts has more letters and digits. Alternative: OCR only pages whose text layer is exactly `""` (simpler; a scan with a stamp or page number in a text layer is then never OCR'd).
4. **OCR language.** Recommended: `eng` only for now, set in the Tika config, unless the spike shows `eng+deu` costs little (then `eng+deu`). Per-document language waits for SEARCH-5. Alternative: all the packs in the image (`eng+deu+fra+ita+spa`), likely several times slower per page.
5. **Rotation.** Recommended: turn on Tesseract's orientation detection (`osd`) if the spike shows it fixes 90°/180° pages for under about 20% more time per page; otherwise leave it off and note sideways scans as a known gap.
6. **A page OCR can't read** (422 or a malformed answer for that one page). Recommended: store `""` with source `ocr` and a warning, so the upload succeeds and the page is not tried again. Alternative: fail the upload.

## As built (ING-3b)

Differences from the design above, and why:

- **Batches inside one stage run.** `OcrStage` commits a batch (`UpsertPageTextsAsync` + `AdvanceAsync(job, worker, Ocr, lease)`, renewing the lease) and carries on in the same run, instead of returning to the pipeline with the job still at `Ocr`. Returning would have needed a new `StageOutcome`, and re-planning after each batch would OCR again every sparse text-layer page whose text layer won `Choose` (it keeps source `TextLayer`), possibly forever when one such page alone outlasts a batch. A retried stage still skips every page already stored with source `Ocr`; only kept text-layer pages are read again, once per retry.
- **`OcrPagePlanner.Choose(sourceFileId, sourceIndex, textLayer, ocrText)`** returns the `PageText` to store; it takes the page's ids because a page without a text layer has no row to take them from. A tie keeps the text layer.
- **`PageTexts.Source`** is stored as the enum's name (`TextLayer`, `Ocr`, `varchar(20)`), like every other enum in `ScriniumDbContext`; Solr gets `text_layer` / `ocr` (`SolrSheetDocument.TextSourceValue`). `Sheet` gained `PageTextSource` (ignored by EF, loaded with `PageText`; `SetPageText(text, source)` sets or clears both).
- **A conversion's pages are not OCR'd** (out of scope: OCR of Office originals); the stage only marks the files `Ready`.
- **A page OCR refuses** is caught as `ExtractionFailedException` only (plus `null`); anything else either retries the stage (`HttpRequestException`, `TimeoutRejectedException`) or fails it as a bug.
- **Pre-existing bug fixed:** `PdfImagePage` (the page PDF Split stores for a JPEG, PNG or TIFF page) saved `/Contents []`: PDFsharp's `page.Contents.CreateSingleContent()` didn't keep the stream, so the image was declared but never drawn. PDFium thumbnails come from the image itself, so it went unnoticed; Tika's PDFBox rendered a blank page and OCR read nothing. The content stream is now written as its own object. Found by the live check; covered by `ImagePageRendererTests.CreatePagePdf_Image_IsDrawnOnThePageWhenThePdfIsRendered` and `TiffPageRendererTests.CreatePagePdf_Frame_IsDrawnOnThePageWhenThePdfIsRendered`.
- **Live check scan:** `SyntheticScan` (a 200 DPI PNG with a `pHYs` chunk, word `scanword` + letters from the run id). A PNG without a recorded resolution (wrapped at 96 DPI) was also read correctly once the page PDF was fixed.