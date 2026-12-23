# Skewed scans get no OCR text

Investigation of 2026-12-22. **Status:** findings and a proposed design; nothing is implemented. **PLAN item:** none yet. Suggested: **ING-10** "Deskew pages before OCR" under "3. Ingestion" (ING-9 is taken). The decisions the user has to make before the work starts are listed under "Decisions for the user".

A future session implementing this should read this whole file, then write `docs/tasks/ING-10.md` from `docs/TASK_TEMPLATE.md` and stop for review, as AGENTS.md "Plan tracking" says.

## Summary

A one-page image-only PDF, a scanned page rotated about 20° in GIMP and exported as PDF, came out of ingestion with no OCR text: no search hits and no text layer in the viewer. Tesseract never found any text on it: Tika's hOCR answer had **0 words**, and the whole page was classified as one picture block (`ocr_photo`). Scrinium's hOCR reader and text-layer writer were never reached.

Three things in the page add up:

1. **The skew, about 20.6° counter-clockwise.** Tesseract only copes with a few degrees of tilt. With the page straightened, it reads the text.
2. **The dark fill around the page.** The export painted the whole PDF page dark navy behind the rotated image. The image's transparent corners therefore show as large dark triangles. These hurt OCR even once the page is straight.
3. **Low contrast after rotating.** Once rotated and resampled, the grey scan comes out much better if it's binarized (turned into pure black and white) first.

Tika's own deskew option finds some text but breaks the word positions. The recommended fix is our own deskew step in the processing worker, before OCR: measure the angle, clean the dark corners, binarize, rotate, OCR, then map the word boxes back onto the original page. It worked end to end in a throwaway C# probe, with the same libraries and the same Tika preset as production (see "Measurements").

## The test file

- `C:\src\uploads\rotated.pdf`, the user's own test upload, **outside the repo**. It's a page of a printed vehicle parts manual (the contents page of a "General information" chapter). Don't copy it into the repo; build a synthetic fixture instead (see "Tests").
- Producer `cairo 1.18.6`, the PDF writer GIMP uses. Page `/MediaBox [0 0 612 792]` (US Letter), no `/Rotate`, no fonts, no text.
- The page content draws, in this order:
  1. `0.0039 0.149 0.322 rg 0 0 612 792 re f`: the whole page filled dark navy (about grey 32 once converted to grey).
  2. A form XObject that draws one image at `852 0 0 -957.36 -120 874.8 cm`, so the image is larger than the page and cropped.
- The image is 3550 × 3989, 8-bit `DeviceGray`, Flate, with an 8-bit `/SMask` (alpha mask). It is exactly 300 DPI on the page (3550 px / 852 pt × 72). 40% of its pixels are fully transparent: these are the corners left over by the rotation, and they show the navy fill.
- The navy fill most likely comes from GIMP's PDF export option that fills transparent areas with the background colour. That is an inference, not checked in GIMP. It doesn't matter for the fix: scanners and phone captures produce dark borders around a tilted sheet too.

## How to reproduce

1. Start a throwaway Tika on another port with the repo's config, so the dev stack is untouched. In PowerShell, because Git Bash rewrites `/tika-config.json` into a Windows path:
   ```powershell
   podman run -d --name ocr-skew-tika -p 127.0.0.1:19998:9998 -v "C:\src\Scrinium\docker\tika\tika-config.json:/tika-config.json:ro" docker.io/apache/tika:4.3.0-full -c /tika-config.json
   ```
2. OCR the file the way `TikaOcr` does:
   ```powershell
   curl.exe -s -X PUT -H "Content-Type: application/pdf" -H "Accept: text/xml" --data-binary "@C:\src\uploads\rotated.pdf" http://127.0.0.1:19998/tika/preset/ocr/xml
   ```
3. The answer's page div holds only:
   ```html
   <div class="ocr_page" id="page_1" title="image &quot;input&quot;; bbox 0 0 2550 3299; ppageno 0; scan_res 300 300">
     <div class="ocr_photo" id="block_1_1" title="bbox 0 0 2550 3299" />
   </div>
   ```
   `HocrReader` turns that into an `OcrPage` with no lines, `OcrStage` stores `""` from OCR, and no text layer is written.
4. Remove the container afterwards: `podman rm -f ocr-skew-tika`.

## Measurements

All runs used Tesseract 5.5.0 inside `apache/tika:4.3.0-full` (the dev stack's image), with the production settings: `eng+deu`, page segmentation mode 1 (Tika's default), hOCR. "Page" means the image cropped to the 612 × 792 pt page at 300 DPI (2550 × 3300), which is what Tika renders.

### What straightening does

The page was rotated by a fixed angle and then OCR'd (page on white, transparency composited on white).

| Rotation applied | Words |
|---:|---:|
| 0° | 0 |
| 10° | 0 |
| 15° | 73 |
| 18° | 101 |
| 20° | 89 |
| 22° | 74 |
| 24° | 76 |
| 26° | 70 |
| 30° | 0 |

At 20° of correction, every contents entry was read correctly; only the dotted leaders came out as noise, as on any contents page. The baseline slope left in the hOCR was −0.011 (about 0.6°), so the true skew is about **20.6°**. Tesseract worked with about 6° of tilt left (15° applied) and failed with about 11° left (10° applied).

### What the dark fill does

| Page, rotated 20.6° | Words |
|---|---:|
| transparency on white | 99 |
| transparency on navy (as the PDF shows it) | 35 |

### Tika's built-in deskew

Tika 4.3's Tesseract parser has `enableImagePreprocessing` and `applyRotation`. With both on, Tika measures the angle with its own Java `ImageDeskew` (a Hough transform) and rotates the image with ImageMagick before Tesseract runs. It was tested as an extra preset in a scratch copy of the config: the `ocr` preset plus `"enableImagePreprocessing": true, "applyRotation": true`.

| Preset | Time for the page | Words | Quality |
|---|---:|---:|---|
| `ocr` (production) | 1.7 s | 0 | nothing read |
| `ocr` + `applyRotation` | 11.4 s | 84 | header and about half the entries right; several lines garbage |

The answer had `ocr_page` `bbox 0 0 6928 7874; scan_res 762 762`. The preprocessing resized the image (ImageMagick's defaults in Tika include a 200% resize) and the rotation enlarged the canvas. The baseline slope left was −0.038 (about 2.2°), so Tika's angle was about 2° short; why was not investigated. **Tika's answer doesn't report the angle it used**: no metadata in the XHTML carries it. The word boxes are therefore in a rotated, resized image that can't be mapped back onto the page. `docs/benchmarks/VIEW-2.md` already notes that `applyRotation` must stay off for this reason.

### The probe: our own deskew in C#

A throwaway console project outside the repo (PDFtoImage 5.2.1 and SkiaSharp 3.119.4, the versions `Scrinium.Ingestion` uses) did the following:

1. **Render** the page with PDFium at 300 DPI. The result was 2550 × 3299.
2. **Measure the skew.** At a quarter of the resolution (75 DPI), mark dark pixels (luminance < 128) and drop the dark regions touching the edge. Then search angles from −45° to +45° in 1° steps, then ±1° around the best in 0.1° steps. For each angle, project the dark pixels onto lines at that angle and score how sharp the row histogram is (sum of squared differences between neighbouring rows). The sharpest angle is the text angle.
   - Result: **20.6° in about 70 ms**. Clear peak: score 7.3e4 at 20°, against about 6e3 for most other angles.
   - Each pixel's weight must be split between the two nearest rows. With plain rounding, angles near ±45° alias into false peaks: the first run picked 45°.
3. **Clean the corners.** Flood from each of the four corners over pixels within 12 grey levels of that corner's colour, but only when the corner is dark (< 128), and paint the flooded pixels white. This removed 13% of the page.
   - A broader rule, "remove every dark region touching the edge", also wiped the black title bar ("GENERAL INFORMATION"), which reaches the page edge. That cost the title and lowered the word count.
4. **Binarize** at a threshold of 60% (grey ≥ 153 → white, below → black).
5. **Rotate** by the angle around the page centre, on white, keeping the canvas size, with **cubic resampling** (`SKSamplingOptions(SKCubicResampler.Mitchell)`). SkiaSharp 3's `DrawBitmap` samples nearest-neighbour by default; that left the letters jagged and cost accuracy.
6. **OCR** by sending the image as `image/png` to the existing `tika/preset/ocr/xml` route. This works without any config change: the preset's `pages` settings only apply to PDFs, and Tesseract reads the PNG directly.
7. **Map back.** Rotate each box corner by −angle around the same centre. Checked by hand: "WARNING" maps to page pixel (85, 1157), which is where it sits on the rendered page.

| Probe variant | Words | Contents entries correct (of 14) |
|---|---:|---|
| no deskew (production today) | 0 | 0 |
| deskew, edge-touching dark removed, nearest-neighbour rotation | 72 | a few; title lost |
| deskew, corner flood fill, nearest-neighbour | 84 | a few; title kept |
| deskew, corner flood fill, cubic | 87 | about 3 |
| deskew, corner flood fill, binarize 60%, cubic | 76 | **14** (one typo: "WARINING") |

Binarizing was checked on its own in the container with ImageMagick, on the same cleaned PDFium render rotated 20.6°: 2 of 14 entries were exact without a threshold, 13 of 14 with `-threshold 60%`. The word count drops with binarizing because the dotted leaders merge into fewer "words"; the count of correct entries is the measure that matters.

Costs measured in the probe: skew measurement about 70 ms per page, and OCR of the straight PNG 1.5 s (the unrotated page took 1.0–2.3 s across runs). The clean and rotate step took 7–8 s, but only because the probe used `GetPixel`/`SetPixel`; production code working on the pixel buffer directly should take well under a second (not measured).

## Why the current code would still need changes

Even when Tesseract finds tilted text, the current code can't show it correctly:

- `OcrLine.TextAngle` is an `int` that only holds 0, 90, 180 or 270, and `HocrReader.NormalizeAngle` rounds Tesseract's `textangle` to quarter turns. Tesseract itself only writes quarter turns there and reports a small tilt as the baseline slope (`baseline`).
- `OcrTextLayer.AppendWord` writes every word horizontal (or at a quarter turn). For angle 0 it uses the baseline slope only to place the word's start point; the word's text matrix isn't tilted. On a tilted page the invisible text would run horizontally across the tilted words. In pdf.js the selection and find highlights would not cover them.
- `OcrBox` is an axis-aligned box. A tilted word's axis-aligned box on the original page is larger than the word, and boxes of neighbouring lines overlap.

## Options

### A. Turn on Tika's `applyRotation`: rejected

It's a one-line preset change, and it gets search text from this page (84 words, much of it garbage). But it is 7× slower, its angle is about 2° off here, and it doesn't report the angle or the resize factor, so the word boxes can't be mapped back. The invisible text layer would land in the wrong place, which breaks VIEW-2. If search text alone were ever worth that, it would need a second preset used only for pages where the normal preset finds nothing; still not recommended.

### B. Deskew in the processing worker before OCR: recommended

The page stays as uploaded in the viewer, and the text layer is written tilted, on top of the tilted words. See "Recommended design".

### C. Store the straightened page as the viewing copy

This uses the same deskew as B, but the page rendition (`RenditionKind.Page`) becomes the straightened, cleaned image, wrapped in a one-page PDF. The text layer stays horizontal, so `OcrTextLayer` and the stored word shape need no angle support. Thumbnails and previews would be made from the straight image too. The cost: the viewer no longer shows the page as uploaded, the stored page becomes a re-encoded image (larger and less faithful than today's page PDF cut from the upload), and the page PDF of an uploaded PDF stops being the original page. The original file stays stored either way. This is a product decision (see "Decisions for the user"); it can also come later as an option on top of B.

### D. Another tool (OCRmyPDF, unpaper, Leptonica's deskew)

Not tested. These add a large new dependency (Python or native tools in the worker image), and as far as known they are built for the small skew of a feeder scanner, not 20° or more. Would need approval, and still wouldn't map boxes back for us. Not recommended unless B turns out too weak on real scans.

### E. Other Tesseract settings

Only page segmentation mode 1 (production) was tested. Other modes (3, 6, 11) were not tried on this page and are unlikely to handle 20° of skew, since the skew limit comes from Tesseract's line finding. Cheap to check during the spec, but don't expect a fix from it.

## Recommended design (option B)

### Where it runs

- **Rendering an uploaded page happens only in the render child process.** The page PDF (`RenditionKind.Page`) of a PDF upload is the uploaded page cut out with PDFsharp, so it is untrusted content. PDFium runs on uploaded content only inside the `render` child process (`RenderCommand`, run by `OutOfProcessDocumentSplitter`), so a crash or hang in PDFium ends only that process.
  - The deskew render, the skew measurement, the cleaning and the rotation must therefore run in the child too, through the existing `IDocumentSplitter.RenderAsync` with a new request kind.
  - Don't render the page PDF with PDFium inside the worker's main process.
- **SkiaSharp and PDFtoImage stay in `Scrinium.Ingestion`**, which the processing worker references and the API does not (AGENTS.md: these packages are approved for the processing worker, never the API). `OcrStage` lives in `Scrinium.Infrastructure`, which the API also references, so `OcrStage` must only see Core types.
- `IPageOcr` today takes a one-page PDF. It needs a second input type (an image, plus how it maps back onto the page), or a sibling method.

### Steps for one page that needs OCR

`OcrStage` decides which pages need OCR, as today (`OcrPagePlanner.PagesToRecognize`). For each such page:

1. **Render for OCR (child process).** Render the page at 300 DPI as it is displayed (crop box, `/Rotate` applied), on white, as Tika renders it today.
2. **Measure the skew (child, pure function).** Use the projection-profile search from the probe, on a quarter-resolution mask with the dark corners removed, over −45° to +45°.
   - Return the angle and a confidence: how far the peak stands above the median score (here about 12×).
   - Quarter turns (a page sideways or upside down) are a different problem; Tesseract already reports them as `textangle`. Keep the search to ±45°.
3. **Decide (pure function).** Deskew only when |angle| ≥ a minimum (suggested 1°) and the confidence clears a threshold. Otherwise OCR the page PDF exactly as today, so ordinary pages see no change in result or cost.
4. **Prepare the image (child, pure functions on a pixel buffer).** In this order: corner flood fill, binarize, rotate with cubic resampling, keeping the canvas size.
   - Write a grey or 1-bit PNG.
   - Add the angle and the image size to the render manifest.
5. **OCR the PNG** through the same Tika preset, with content type `image/png`.
   - `TikaOcr`'s answer handling assumes a PDF: `HocrReader.ReadPdf` returns `null` when the answer's `Content-Type` isn't `application/pdf`. It needs an image path, or a check that accepts the expected image type.
6. **If the deskewed OCR finds nothing, fall back** to OCR of the page PDF as today, so a wrong angle never loses text that the normal path would have found.
7. **Map back onto the page.** Store the words in the coordinates of the page image as displayed (as today), together with the rotation, so the layer can be written tilted. Two possible shapes:
   - **Page-level skew (simpler, suggested):** `OcrPage` gets a `Skew` (degrees, counter-clockwise, 0 by default) and keeps the boxes in the straight image. Writers and readers turn a straight-image point into a page point by rotating it around the image centre. The stored JSON (`OcrWordsJson`, `{"w":…,"h":…,"l":[…]}`) gets one more field, for example `"k":20.6`.
   - **Per-line angle:** `OcrLine.TextAngle` becomes a `double`, and boxes are stored on the page as rotated rectangles. More general, but every consumer changes.

   Breaking changes to the stored words are allowed during development (AGENTS.md); no migration of stored words is needed.
8. **Write the text layer tilted.** `OcrTextLayer` turns each word's text matrix by `/Rotate` + `textangle` + skew. It also computes each word's baseline start in straight-image coordinates (as today for angle 0, including `BaselineSlope`) and maps that point onto the page before the existing pixel-to-user-space mapping (`PageGeometry`). The word length and the `Tz` stretch are measured along the straight line, so they don't change.
9. **Choose and store as today.** `OcrPagePlanner.Choose` and `OcrLayeredPages.PutOcrAsync` work unchanged on the resulting `OcrPage`.

### Configuration

Add these to `OcrOptions`, each documented with the value measured here:
- `DeskewMinDegrees` (suggested 1.0);
- `DeskewMaxDegrees` (45);
- the peak-confidence threshold;
- the binarize threshold (60%);
- the corner-fill tolerance (12 grey levels).

Possibly also an on/off switch, on by default.

### Cost

For a page that is not skewed: one extra 300 DPI render in the child process, plus about 70 ms of measuring, on top of today's 0.4–2 s of OCR per page.
- The render is the larger cost. If that matters for long scans (ING-7), the measurement could use a lower-resolution render, or the thumbnail already made at Split.
- A deskewed page also pays for the clean and rotate step (well under a second once written on the pixel buffer; not measured) and a PNG upload to Tika instead of the page PDF.

## Tests

Follow AGENTS.md "Copy these files". In outline:

- **Skew measurement** (pure, `tests/Scrinium.Ingestion.Tests`): synthetic text images made in the test (lines of text drawn with SkiaSharp, then rotated by a known angle). The estimate is within 0.3° for −40°, −20.6°, −3°, 0, 3°, 20.6° and 40°. A blank page and a page of noise give low confidence. A page with dark corners gives the same angle as on white.
- **Pixel steps** (pure):
  - the corner flood fill whitens a dark corner region and keeps a dark bar that touches only one edge;
  - binarize at the threshold;
  - rotation keeps the canvas size.
- **Mapping:** a point rotated forward, then back, returns within a pixel. A known word box in the straight image lands where expected on the page, for skews of both signs and for each `/Rotate`.
- **Text layer** (`OcrTextLayerTests`, using pdf.js-free checks as today): a word at skew 20° gets a text matrix turned by 20° and starts at the mapped baseline point. Skew 0 gives exactly today's output.
- **Stored words** (`OcrWordsJsonTests`): the skew round-trips; a blob without it reads as 0.
- **`OcrStage`** (Moq / fakes as today):
  - a skewed page goes through the deskew path;
  - a straight page goes through the PDF path;
  - an empty deskewed answer falls back to the PDF path.
- **Container test** (`TikaOcrTests` in `tests/Scrinium.Containers.Tests`): a synthetic page with known text, rotated 20° on a dark fill and saved as an image-only PDF, reads its known words through the real Tika with deskew, and none without it.
- **UI live check:** extend `OcrSearchCheck` or add a check with the same synthetic skewed scan. The scan is found by a word on it, and the viewer's OCR text layer covers the tilted words. Look at the screenshots.
- **Fixture:** build it from `SyntheticPdf` (or the `SyntheticScan` helper the live check uses) and synthetic text only. Don't commit `C:\src\uploads\rotated.pdf` or any other real document.

## Decisions for the user

Decide these before the spec is written:

1. **What the viewer shows: option B or C?** B (recommended) keeps the page as uploaded and tilts the text layer. C stores and shows a straightened, cleaned page image instead. B can come first, with C added later as an option.
2. **The PLAN item.** Add "ING-10 Deskew pages before OCR" under "3. Ingestion", and decide its priority against the POC slices.
3. **Packages.** None are needed for option B: SkiaSharp and PDFtoImage are already approved in the processing worker. Option D (OCRmyPDF, unpaper, Leptonica) would need approval, and isn't recommended.
4. **Design decisions in `docs/ARCHITECTURE.md`.** The OCR text layer is a VIEW-2 decision. Changing the stored word shape (adding a skew) and writing tilted text should be confirmed. AGENTS.md asks for the user's agreement before changing a listed design decision.
5. **Cost.** Is an extra 300 DPI render per OCR'd page acceptable? The alternatives are a lower-resolution measurement render, or deskewing only after a page's normal OCR finds nothing (cheaper for straight pages, but twice the OCR time for skewed ones).
6. **The fallback rule.** When both the deskewed and the normal OCR find text, should the one with more words win, the one with higher mean confidence, or always the deskewed one? Suggested: deskewed, unless it found nothing.
7. **Image uploads.** JPEG, PNG and TIFF pages go through the same OCR stage today, so they would be covered too. Confirm that scope.
8. **Larger angles.** Pages tilted more than 45°, but not by a quarter turn, are out of scope unless you want them.

## Appendix: the throwaway artifacts

The probe and the scripts were in a session scratch folder (`%LOCALAPPDATA%\Temp\claude\…\scratchpad\hocr-rotation\`). A temp folder can be cleared at any time, so don't rely on it; this document has what is needed to redo the work. They were:

- `DeskewProbe/Program.cs`: the C# probe (render, measure, clean, binarize, rotate, OCR through Tika, map back).
- `scripts/extract.py`: decodes the PDF's image and alpha mask.
- `scripts/variants.sh`: the ImageMagick and Tesseract runs inside the Tika container.
- `scripts/tika-config-scratch.json`: the repo config plus an `ocrdeskew` preset with `applyRotation`.
- `out/`: the hOCR answers and the straightened page images.
