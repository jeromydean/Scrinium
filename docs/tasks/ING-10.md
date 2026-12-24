# ING-10: Straighten pages OCR can't read

**PLAN item:** Backlog §3, ING-10. **Status:** built 2026-12-24, in the session that settled the decisions. Investigation: [OCR_SKEWED_SCANS.md](../OCR_SKEWED_SCANS.md). Measurements behind every number: [benchmarks/ING-10.md](../benchmarks/ING-10.md).

**Goal:** A scan that lies crooked, or is faint or shadowed, gets its OCR text and a text layer that sits on its words, while the page people see stays as uploaded.

## Decisions already made (don't revisit)

By the user, 2026-12-24:

1. **The viewer shows the page as uploaded** (option B). The text layer is tilted to match. A straightened page would lose gray and color, and a wrong angle would show a wrong page.
2. **Only pages OCR read poorly are straightened**, not every page. Good scans cost nothing extra. Accepted: a page read confidently except for a shadowed part is not noticed.
3. **A "Straighten" button in the viewer** is its own item, UI-40.

Settled by measurement. Where this differs from the investigation, this holds:

4. **OCR first, straighten second.** The investigation proposed measuring every page first.
5. **When** (`OcrReadQuality.NeedsStraightening`): under 100 letters and digits in words with a confidence of 60 or more, a mean confidence under 80, a median line tilt of 2° or more, or most words on sideways lines (Tesseract gives those no slope).
6. **Which read is kept** (`PrefersStraightened`): the copy's, unless it has under 80% of the first read's letters.
7. **Any angle.** Rows and columns are both scored within ±45°; Tesseract handles the quarter turn that is left.
8. **Local threshold** instead of a fixed 60%, which reads nothing on dark or gray paper.
9. **The copy goes to Tika as a one-page PDF**, one image pixel per rendered pixel. `IPageOcr`, `TikaOcr`, `HocrReader` and the preset are unchanged. The investigation proposed a PNG and a second path through them.
10. **The canvas grows** when the page is turned, so no text in a corner is cut off.
11. **Page-level skew:** `OcrPage.SkewDegrees`, stored as `"k"` in the words blob only when it isn't 0. Boxes stay those of the upright text. This extends VIEW-2's stored words; other pages' blobs don't change, so no dev stack reset is needed.
12. **Not a `RenditionKind`.** Kinds can be asked for through the API and are stored. It is a flag on the child process's job instead.
13. **It runs in the `render` child process**, since PDFium draws an uploaded page. `OutOfProcessDocumentSplitter` has both roles, as `TikaExtractor` does.
14. **A second read never fails an upload.** No copy, an OCR answer with an error, or a timeout keeps the first read. Only an unreachable OCR retries the stage, as for the first read.
15. **At most 25 megapixels** are rendered (300 DPI up to about A3). A phone photo without a recorded resolution would otherwise be over 100.
16. **No package and no settings.** The numbers were measured together and are documented constants.

## How it works

`OcrStage.RecognizeAsync` reads the page as before. If `NeedsStraightening`, `IPageStraightener.StraightenAsync` runs the child, which renders the page in gray (`PdfPageRenderer.RenderForOcr`), cleans it (`PageCleaner`), measures it (`SkewEstimator`), turns it and wraps it (`PageStraightener`). OCR reads the copy, `StraightenedPage.PlaceOnPage` takes the copy's margins off the boxes, and `OcrTextLayer` turns each word's start point and text matrix by the skew. The upload's timeline says "Read 3 pages by OCR, 1 straightened".

## Tests

- **Core:** `OcrReadQualityTests`, `StraightenedPageTests`, `OcrWordsJsonTests` (skew).
- **Ingestion:** `PageCleanerTests`, `SkewEstimatorTests`, `PageStraightenerTests`, `RenderLimitsTests` (`OcrSize`), `RenderJobTests`, `OutOfProcessDocumentSplitterTests` (`StraightenAsync_*`), `OcrTextLayerTests` (`Apply_TiltedPage_*`), `IngestionPipelineTests` (tilted, read well, worse, failing and unreachable second reads).
- **Processing:** `RealRenderProcessTests.StraightenAsync_SyntheticPdf_MakesTheCopyInTheChildProcess`.
- **Containers:** `TikaOcrTests.PageStraightener_*`, with the real Tesseract at 20°, −12° and 110°. For image upgrades (asked for by the user), `NeedsStraightening_UprightScan_IsFalse`, `RecognizeAsync_ScanTiltedSlightly_ReportsTheSlopeOfItsLines`, `RecognizeAsync_ScanTurnedSideways_ReportsSidewaysLines` and `PlaceOnPage_ScanTiltedLeft_PutsTheFirstWordWhereItWasDrawn` check what the rules read from Tesseract's answer. The images are the ones pinned in `docker-compose.yml`, so these run against a new version as soon as it is pinned.
- **Live check:** `viewer-webview` opens a scan lying 20° off and checks its words, find marks and layer.

## Out of scope

- Reading documents again that were uploaded before this. Upload the file again under a new content hash, or reset the dev stack.
- Perspective and curled pages from phone photos.
- Tilt in pages that keep their own text layer. That includes a straightened page's own PDF when it is uploaded again: Tika breaks its tilted words into pieces (ING-11).
