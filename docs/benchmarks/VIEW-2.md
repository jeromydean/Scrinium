# VIEW-2: OCR text layer spike

Run 2026-12-22 against `apache/tika:4.3.0-full` (Tika 4.3.0, Tesseract 5.5.0), the dev stack's image. A throwaway Tika container on port 9997 ran the dev stack's `docker/tika/tika-config.json` plus one extra preset, so the dev stack stayed untouched. The harness was a throwaway console project outside the repo. It referenced `Scrinium.Ingestion` (PDFium renderer, `PdfImagePage.Deflate`) and `Scrinium.DocumentGenerator` (`SampleScanner`), so the scans are the ones the sample set makes. pdf.js was the repo's vendored 6.5.438 build, run in headless Edge through the DevTools protocol.

Pages (synthetic or public, no real data):
- **probe-letter:** a Letter page with three lines of Arial (English and German with umlauts), as an image-only PDF.
- **form-scan, form2-scan:** page 1 of `samples/cms1696.pdf` and `samples/cms40b-e.pdf` through `SampleScanner` (300 DPI grayscale JPEG, image-only PDF), as the sample set's scans are made.
- **rotate90-upright:** form-scan drawn turned on a landscape media box with `/Rotate 90`, so it displays upright (a portrait scanner storing a landscape sheet).
- **sideways-no-rotate:** the same without `/Rotate`, so the text displays sideways.
- **cropbox-offset:** form-scan on a larger media box, offset by (50, 60) pt, with a crop box that shows only the scan.

## hOCR through a Tika preset

Tika 4.3's Tesseract parser has `outputType` (`TXT`, `HOCR`). A preset with `"tesseract-ocr-parser": {"language": "eng+deu", "outputType": "HOCR"}` (the rest as today's `ocr` preset) answers `PUT tika/preset/<name>/xml` with the hOCR inside the page div: `div.ocr_page` (`bbox 0 0 w h; scan_res 300 300`), `ocr_carea`, `ocr_par`, `span.ocr_line` (`bbox`, `baseline`, `x_size`, and `textangle 90` for vertical lines) and `span.ocrx_word` (`bbox`, `x_wconf`, sometimes `lang`). The client still sends only the file. `server.endpoints` doesn't change.

- **Same words as today.** On form-scan, form2-scan and probe-letter, the words of the plain `ocr` answer and the hOCR words are the same sequence (481, 286 and 19 words, identical). Tesseract makes both from one recognition. So one hOCR request can replace today's request, with the page text built from the words (words joined by spaces, lines by newlines). Today's reader would put every word on its own line, because hOCR puts each word span on its own line.
- **No extra time.** Plain against hOCR, per page: 2.09 / 2.24 s, 1.50 / 1.45 s, 2.04 / 2.06 s, 1.78 / 1.81 s (warm). The differences are noise.
- **Coordinates are in the displayed page.** Tika renders the page at its displayed rotation, cropped to the crop box: `rotate90-upright` came back 2711 × 3507 (portrait), like the upright page. `applyRotation` stays off (it would rotate the image before OCR, and the boxes would no longer match the page).

## Results

### Mapping boxes onto the page

hOCR pixels map to the displayed crop box with `scale = displayed width (pt) / ocr_page width (px)`. That is 72/300 at today's 300 DPI, but taken from the answer so a DPI change can't break it. Then the page's `/Rotate` maps displayed points into user space: a rotation by `/Rotate` degrees counter-clockwise around the crop box corner that is displayed bottom-left (`(x1,y1)`, `(x2,y1)`, `(x2,y2)`, `(x1,y2)` for 0, 90, 180, 270). Each word's text matrix turns by `/Rotate` + the line's `textangle`.

The red boxes of a debug overlay, drawn through this mapping and rendered by PDFium, sat on the words on all five page shapes (plain, `/Rotate 90`, crop box offset, sideways text, the Letter probe).

### The text layer in pdf.js

Each word was written as invisible text (`3 Tr`) in Tesseract's glyphless font, the way Tesseract's own PDF renderer does it: Type0, Identity-H, every glyph 500 units wide, an identity `ToUnicode`, `CIDToGIDMap` to glyph 1. The font is `pdf.ttf` from the Tika image's `tessdata`, 572 bytes, Apache-2.0. The size is the line's `x_size`, the start is the word's left end on the line's baseline, and `Tz` stretches the word plus its trailing space to reach the next word. One content stream is appended, after the page's own content wrapped in `q`/`Q`.

Measured in pdf.js 6.5.438 with its `TextLayer`. **Coverage** is the share of each OCR word box covered by the span pdf.js made for it. **Lines found** and **phrases found** check whether the OCR lines and three-word phrases occur in pdf.js's text content (what find in the document will search). **Selection = OCR** checks whether selecting the whole layer gives exactly the OCR text (whitespace collapsed).

| Page | Words | Coverage (median) | Words > 80 % covered | Selection = OCR | Lines found | Phrases found |
|---|---:|---:|---:|:---:|---:|---:|
| probe-letter | 19 | 0.961 | 100 % | yes | 3 / 3 | 3 / 3 |
| form-scan | 481 | 0.988 | 96.3 % | yes | 47 / 47 | 69 / 69 |
| form2-scan | 286 | 0.967 | 97.6 % | no (3 vertical lines in another order) | 30 / 30 | 41 / 41 |
| rotate90-upright | 481 | 0.989 | 96.5 % | yes | 47 / 47 | 69 / 69 |
| cropbox-offset | 481 | 0.988 | 96.3 % | yes | 47 / 47 | 69 / 69 |
| sideways-no-rotate | 474 | 0.771 | 4.6 % | no (order) | 45 / 45 | 67 / 68 |
| *Tesseract's own PDF:* form-scan | 481 | 0.939 | 92.9 % | no | 36 / 47 | 61 / 69 |
| *Tesseract's own PDF:* form2-scan | 286 | 0.940 | 96.5 % | no | 25 / 30 | 39 / 41 |

- Span height is about 1.2 times the word box (the font's ascent covers capitals and ascenders), and the span centre is within 0.1–0.13 word heights of the box centre. Selecting and copying feels like a text PDF.
- **Sideways text** works, with a looser fit (vertical words, lower coverage, but all lines found). It is rare: a page scanned sideways without `/Rotate`. The viewer's rotate turns it upright.
- **`/Rotate` pages need pdf.js's rotation rules for the text layer** (`.textLayer[data-main-rotation="90"]` and so on, from `pdf_viewer.css`). Without them, the layer of a `/Rotate 90` page sat a page width away (coverage 0). The same rules make the viewer's own rotate (UI-18) keep the layer on the page.
- **Junk words from form fields.** Empty comb boxes and field borders come back as words such as `|` or `)` with no letters or digits, often at the far end of a line. Stretching the space before them makes long empty spans across the field (visible in the tinted screenshots). The fix for the build: leave words with no letter or digit and low confidence out of the layer (they stay in the page text, as today), and never stretch a space across a gap wider than about 1.5 line heights; start a new run there.
- **Tesseract's own PDF** (`tesseract … -c textonly_pdf=1 pdf`, same image, same languages, 1.5–2.1 s, about as fast as Tika): selection works, but its spacing breaks phrases across form columns (36 of 47 lines found against 47 of 47), and placing it over a `/Rotate` page needs extra handling (the spike's naive overlay was misplaced). It also needs the `tesseract` CLI next to the worker, which Tika doesn't expose. Not used.

### Size

| Page | Page PDF | With text layer | Added | Word boxes as compact JSON, gzip |
|---|---:|---:|---:|---:|
| probe-letter (19 words) | 127,803 B | 132,121 B | 4.3 KB (3.4 %) | 0.3 KB |
| form2-scan (286 words) | 511,435 B | 519,600 B | 8.2 KB (1.6 %) | 3.7 KB |
| form-scan (481 words) | 719,755 B | 730,479 B | 10.7 KB (1.5 %) | 5.8 KB |
| Tesseract's own, form-scan | 719,755 B | 728,404 B | 8.6 KB (1.2 %) | – |

About 4 KB per page (font, maps, PDFsharp's rewrite) plus about 14 bytes per word. The hOCR answer itself is about 70 KB for a dense page (11 KB gzipped); only the words need keeping.

## What this settles

1. **hOCR through a preset works, and it costs nothing.** The `ocr` preset switches to `outputType: HOCR`. `TikaOcr` reads words, lines and the page size, and builds the page text from the words, so there is still one request per page and the same words as today.
2. **Rewrite the page PDF after OCR, in the Ocr stage.** OCR runs after Split stored the page PDF (OCR reads the page PDF; reversing that would need a second render path), and before Attach, so no sheet is visible before its layer exists and no viewer has cached the page without it.
3. **Keep the word boxes, as a blob per page.** Renditions are a cache (INGESTION.md §5): a page PDF rendered again from the original (`RenditionRequestProcessor`, or the Ocr stage's own re-render) would lose a layer that existed only inside it. So the words are stored on their own, keyed like page texts (source file, page), and every path that writes a page PDF of a page that has words applies the layer. A blob, not a PostgreSQL column: 3–6 KB per dense page gzipped, which at a million OCR'd pages is gigabytes better kept out of the database. The boxes also leave the door open for highlighting hits on thumbnails or previews later.
4. **Write the layer ourselves with PDFsharp,** with the mapping above and Tesseract's glyphless font, not Tesseract's PDF output. It fits better in pdf.js, finds every phrase, and handles `/Rotate` and crop boxes.
5. **pdf.js gives selection, copy and find for free;** slice 3's marks on the page then work on scans too. The viewer needs pdf.js's text layer CSS, including the rotation rules.