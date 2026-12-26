# ING-8: Searchable barcode values

**PLAN item:** ING-8. **Status:** built 2026-12-26. Measurements behind the numbers: [benchmarks/ING-8.md](../benchmarks/ING-8.md).

**Goal:** Searching for the value of a barcode finds the page it is on, and the inspector shows which barcodes a page has.

## For the user to confirm

Written as recommended; change any of them in the review.

1. **What matches:** the whole value or its beginning (`INV-2736*`), ignoring case. Not a part from the middle: a web address in a QR code would otherwise make common words such as "doc" match every page with such a code. A value with spaces or `|` needs quotes.
2. **Types read by default** (widened after the user asked, 2026-12-26):
   - 1D: Code 128, Code 39, Code 93, Codabar, EAN-13, EAN-8, UPC-A, UPC-E, GS1 DataBar (all forms), and ITF-14 (the carton code).
   - 2D: QR, Micro QR, rMQR, DataMatrix, PDF417, MicroPDF417 and Aztec.
   - Off, can be turned on: **ITF of other lengths**, which returned parts of numbers as if they were whole, and **MaxiCode**, which couldn't be tested (the generated symbols weren't read). Telepen and the pharmacy codes (Code 32, PZN) stay off too: untested.
3. **Where barcodes are shown:** on the inspector's Text tab, above the page's text, each with its type and a copy button.

## Decisions already made (don't revisit)

By the user, 2026-12-26:

1. **ZXingCpp 0.5.4**, pinned, in `Scrinium.Ingestion` only and run only by the processing worker. Never in the API.
2. **ING-8 is searchable values only.** Splitting scans is ING-14; filling fields, tags and access is ING-15.

Settled by measurement or by the existing design:

3. **A stage of its own, `Barcodes`, between Extract and Ocr.** Ocr marks the file ready, and a ready file's texts and barcodes must exist, because later uploads of the same content reuse it.
4. **It runs in the `render` child process** (`RenderJob` gets a flag, as `Straighten` did). ZXingCpp is native code reading untrusted uploads, so a crash must end only the child.
5. **20 pages per child process**, one after another, read from the source file (or its PDF conversion). The lease is renewed and progress reported after each. Nothing is stored until the stage ends, so a retry starts the stage again.
6. **300 DPI, in gray**, with the existing 25-megapixel limit (`RenderLimits.OcrSize`). `IPageSource` gets a gray render for all its sources; today only `PdfPageRenderer` has one (`RenderForOcr`).
7. **Tilted pages are turned first:** `SkewEstimator.Measure` on the page as it is; from 5° and with `PageStraightener.MinSharpness`, read `PageStraightener.Rotate`'s result instead of the page. No `PageCleaner`: it found slightly less.
8. **Overlapping results:** of results within 8 mm of each other, keep the one with the most scan lines, then the largest. The same code twice in different places on a page is stored twice, each with its position; the index gets each value once.
9. **Barcodes never fail an upload.** When a child crashes, times out or rejects its pages, they are read again one at a time; a page that fails again is logged and has no barcodes.
10. **Only text values are stored.** Results the library reports as binary are left out, and control characters are removed (PostgreSQL can't store NUL).
11. **Keyed by page** (`SourceFileId`, `SourceIndex`, `Ordinal`), like page texts, so moving or promoting a sheet doesn't touch them. A row holds the type, the value and the position.
12. **Index field `barcodes`:** a `keyword` with a lowercase normalizer, holding the values without their types, added to `OpenSearchMainQuery.SearchFields`.
13. **The position is stored** (asked for by the user, 2026-12-26), so the code can be marked on the page later (UI-45). It is the four corners, not an upright box, so it also fits a tilted code: top left, top right, bottom right, bottom left as the code itself reads. Each is a fraction (0 to 1) of the width and height of the page as shown, so it doesn't depend on a resolution. For a page that was turned before reading, the corners are turned back onto the original page. The position is not indexed.
14. **ITF-14 is checked by us:** `BarcodeResultFilter` keeps an ITF result only with 14 digits and a valid check digit, unless ITF of any length is turned on. ZXingCpp 0.5.4 accepts its `ITF14` format but still returns ITF codes of every length.
15. **No values in logs or in the upload's timeline**, only counts ("Found 3 barcodes on 2 pages"). A barcode can hold a person's number.

## Done when

Three slices, each of which leaves the build green and can be a session of its own.

**Slice 1: read and store**
- `BarcodeResultFilter` (Core, pure) applies decisions 8, 10 and 14. Tests: one result, a fragment beside its whole code, two separate codes, the same code twice, a control character, a binary result, ITF with 14 digits and a right or wrong check digit, ITF with 10 digits, none.
- The child process returns the barcodes of the pages asked for in its manifest. Tests use generated pages for each default type, a page tilted 10°, a sideways page, a page with two codes, and a page without any.
- The stored corners of a QR code are within 1 mm of where it was drawn, on an upright, a sideways and a tilted page.
- `BarcodeStage` stores the values with the stage's advance, in one transaction. Tests: a PDF, a TIFF, an Office conversion, a lost lease, a crash that affects one page only, and a second upload of the same content that reads nothing.
- `Processing:Barcodes:Enabled` (default on) and `Processing:Barcodes:Formats` are validated at startup; an unknown type stops the worker with a clear message. Turned off, the stage advances at once.
- The Processing screen shows a "Barcodes" chip between "Text" and "OCR".
- An EF migration adds `PageBarcodes`, deleted with its source file.
- ZXingCpp's license and those of its bundled code are in `third-party/`, and `dotnet list package --vulnerable` is clean.

**Slice 2: search**
- A sheet's index document carries its values, also after a rebuild, a move and a promotion.
- Container tests: the whole value, another case, a prefix and a quoted value with `|` find the page; a middle part doesn't; a user without access to the document doesn't find it.

**Slice 3: show**
- `GET /api/sheets/{id}/text` also returns the page's barcodes (type, value and corners), under the same access check.
- The inspector's Text tab lists them with a copy button that has an accessible name, and shows nothing extra for a page without barcodes.
- A UI live check `barcodes` uploads a generated page, finds it by the barcode's value and sees the value in the inspector. The value must not be printed as text on the page, or OCR would find it too.

**Every slice:** the Definition of done in AGENTS.md passes, including `.\docker\container-tests.ps1`. After slices 1 and 2, reset the dev stack (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`). Slice 1 also adds the stage to `INGESTION.md`.

## Files

| Slice | Change | Copy |
|---|---|---|
| 1 | `src/Scrinium.Core/`: `Models/PageBarcode.cs`, `Models/IngestionStage.cs`, `Ingestion/IngestionStages.cs`, `Ingestion/BarcodeResultFilter.cs`, `Interfaces/IPageBarcodeReader.cs`, `Uploads/UploadStageChips.cs` | `PageText.cs`, `IPageStraightener.cs` |
| 1 | `src/Scrinium.Ingestion/`: `Rendering/BarcodeReader.cs`, `IPageSource.cs` and its renderers, `RenderJob.cs`, `RenderCommand.cs`, `RenderManifest.cs`, `OutOfProcessDocumentSplitter.cs` | how `Straighten` was added |
| 1 | `src/Scrinium.Infrastructure/`: `Services/Processing/BarcodeStage.cs`, `BarcodeOptions.cs`, `IngestionPipeline.cs`, `Persistence/`; `src/Scrinium.Processing/Program.cs` | `ExtractStage.cs`, `OcrOptions.cs` |
| 2 | `Sheet.cs`, `SheetRepository.cs`, `Search/OpenSearch/` (fields, mapping, document, main query) | `page_text`, `doc_number` |
| 3 | `SheetTextResponse.cs`, `BundleReader.cs`, `InspectorViewModel.cs`, `InspectorPanel.axaml`, `LiveCheck/Checks/BarcodeCheck.cs` | `PageTextSearchCheck.cs` |

## Expected cost

About 0.3 s a page at 300 DPI on the dev machine: render 0.07, measure the tilt 0.09, read 0.09 to 0.14. Turning a tilted page adds 0.26 s. A 500-page file takes about 2.5 minutes more. Measure it again when slice 1 is built. If it is too slow, the first thing to try is running several child processes at once.

## Out of scope

- Splitting scans (ING-14); fields, tags, access and routing (ING-15).
- A search filter or facet for barcodes.
- Marking the code on the page (UI-45). Its data is stored and returned by the API here, so it needs no new upload or schema change.
- Documents uploaded before this: upload them again after a dev stack reset.
- Creating barcodes or separator sheets.

## Not verified yet

**No real scan with a barcode has been read.** Before ING-14 or ING-15 acts on a value, test real scans (labels, stamps, low toner, handwriting across the code). Tilted pages on a dark background weren't tested either: the tilt is measured on the page without cleaning, so such a page may be read as it is.

## As built (2026-12-26)

- **The index field is `text`, not `keyword`** (changes decision 12). A `keyword` field can't drop stop words, so a query such as "the invoice" had to find "the" as a barcode and found nothing; three existing container tests failed. `barcodes` keeps each value as one lowercase word (`OpenSearchMapping.BarcodeAnalyzer`) and drops stop words from the query. What matches is as specified.
- **A 1D code needs 3 scan lines** (added; GS1 DataBar excepted). In the sample set, 1 of 3,254 pages gave an EAN-13 number that wasn't there: a text page of a converted DOCX, read by 2 lines. A real code only 1.4 mm high gives 7. All 196 barcodes drawn on the set were read, each on its page and with its value.
- **UPC codes are stored as printed:** UPC-A with 12 digits and UPC-E with 8. ZXingCpp reports UPC-A as an EAN-13 number with a leading 0.
- **GS1 codes** have no parentheses around their identifiers; a DataBar value is `01` and the 14-digit number.
- **A Data Matrix or other code with raw control characters** is reported as binary by the library, so it is left out (decision 10).
- **Two real labels closer than 8 mm lose one** (decision 8). When one is a 1D and the other a 2D code, the 1D code stays.
- **Cost:** about 0.18 s a page for PDFs with text and 0.20 s for scans, plus 1 to 3 s for the first, cold child process (80 pages each, 20 per process, Windows dev machine). Less than the 0.3 s expected, so one child process at a time is enough.
- **ZXingCpp also draws** the synthetic codes of the sample data, the live check and the tests (approved by the user 2026-12-26). The API doesn't run it.
- **A result row says "Matches on page 2"** for a match in a barcode, without a snippet, because snippets come from the page text only.