# ING-3: OCR spike

Run 2026-12-21 against `apache/tika:4.3.0-full` (Tika 4.3.0, Tesseract 5.5.0, leptonica 1.86.0, language packs `deu eng fra ita jpn osd spa`; ImageMagick is in the image too), the same image as the dev stack. A second container on port 9997 ran the dev stack's `docker/tika/tika-config.json` plus test presets, so the dev stack's Tika stayed untouched. Dev machine: 32 cores; Tika sized its pool to 4 forked children of `-Xmx1g`.

Files:
- **Synthetic scans** with known English or German text (no real data): a page drawn with Arial 11 pt at 300 and 200 DPI, wrapped in a one-page PDF as Split does for an image page; the same page with noise, blur and 1.5° skew; a 1-bit 200 DPI "fax" (noise, −1° skew, Group 4 TIFF and PDF); rotated 90° and 180°; a low-contrast "photo" (JPEG quality 70, and as PDF); Times 9 pt; a German page with umlauts and ß; a blank page with specks; a page that is only a drawing. The JPEG, PNG and TIFF were also sent on their own (option B).
- **Real layouts:** the five smaller public CMS PDFs in `samples/` (2–26 pages, forms and tables), OCR'd with the text layer ignored, and each page's OCR text scored against its own text layer. Single pages of `10050-medicare-and-you.pdf` (split with PDFsharp) for the sparse pages.

Word accuracy: the share of the reference's words (lowercase `\w+`) that the OCR text contains in the same order (`difflib` matching blocks). Against a form's text layer it is pessimistic: the reading order of columns and fields differs between the layer and OCR.

## How OCR is switched on for some requests only

Tika 4.x has no per-request OCR headers. It has two ways:

| Way | How it works | Verdict |
|---|---|---|
| **Presets** (Tika 4.1+) | A top-level `"presets": {"<name>": { …parse-context… }}` in `tika-config.json`. Each preset is a named parse-context fragment laid over the server's `parse-context` (keys it names replace the server's; the others, e.g. `timeout-limits` and `skip-embedded-document-selector`, stay). Called with `PUT /tika/preset/<name>/xml` (also `/text`, `/html`, `/md`, `/json`). The client sends only the file, never config. No `server.endpoints` entry beyond `tika` is needed. An unknown name is a 404. `/meta` has no preset route (404) | **Chosen.** The OCR settings are fixed on the server; nothing a request sends can change them |
| `allowPerRequestConfig: true` | Opens `POST /tika/config/*` (multipart: `file` and a JSON `config` part). A request may then set any parser option the server doesn't mark operator-only, and may tighten limits | Not used. It is off by default and stays off: `/tika/config/xml` answers **403** |

With the preset in place, `PUT /tika/xml` still returns an empty page for a scanned page and `/meta` has no OCR keys beyond `pdf:ocr-page-count`, so the ING-5 requests keep OCR off.

## Results

### What to send (spec options A, B, C)

| Sent | Answer | Verdict |
|---|---|---|
| **A:** the one-page PDF, preset with `pages.text = OCR` | `<body><div class="page"><div class="ocr">…text…</div></div></body>`: exactly one page div; the text sits in a nested `ocr` div, which `TikaPageTextReader` already reads as page text. A text layer is ignored in this mode | **Chosen**: one path for every format, one page per request |
| **B:** the JPEG, PNG or TIFF itself | Same accuracy and 0.15–0.25 s faster, but the XHTML has **no page div** (the text sits in the body) and a multi-frame TIFF comes back as one text | Not used: needs a second reader and doesn't split TIFF frames |
| **C:** our own PNG render | Not measured: A was already at 1.000 on every synthetic English page, so there was nothing to win | – |

### Synthetic scans (preset `ocr`, 300 DPI render, `eng`)

| File | Time per page (first, warm) | Word accuracy |
|---|---:|---:|
| 300 DPI clean | 1.01 s, 0.77 s | 1.000 |
| 300 DPI noise + 1.5° skew | 0.92 s, 0.91 s | 1.000 |
| 200 DPI clean | 0.67 s | 1.000 |
| 200 DPI 1-bit fax (PDF) | 0.64 s | 1.000 |
| 300 DPI low-contrast photo (PDF) | 0.82 s | 1.000 |
| Times 9 pt | 0.67 s | 1.000 |
| Rotated 90° | 0.69 s | 1.000 |
| Rotated 180° | 0.69 s | 1.000 |
| German, `eng` | 0.58 s | 0.845 (umlauts lost: "fur", "Grossere") |
| German, `eng+deu` | 0.73 s | 1.000 |
| German, `eng+deu+fra+ita+spa` | 0.85 s | 1.000 |
| English, `eng+deu` / all five | 0.74 s / 0.84 s | 1.000 / 1.000 |
| Blank page with specks | 0.40 s | `""` |
| Drawing only | 0.47 s | `""` |

**Rotation needs nothing:** Tika's default page segmentation mode (`pageSegMode` `1`: automatic, with orientation and script detection through `osd`) read the 90° and 180° pages perfectly. `applyRotation` (ImageMagick) gave the same text for about 0.05 s more, so it stays off (review question 5).

### Real layouts (CMS forms, text layer as reference)

| File | Pages | 300 DPI `eng`: per page, mean / worst accuracy | 200 DPI `eng` | 300 DPI `eng+deu` |
|---|---:|---|---|---|
| CMS10106 | 3 | 1.38 s, 0.987 / 0.985 | 1.11 s, 0.986 / 0.975 | 1.67 s, 0.992 / 0.989 |
| cms-l564e | 2 | 1.57 s, 0.955 / 0.923 | 1.31 s, 0.952 / 0.917 | 1.92 s, 0.966 / 0.943 |
| cms1696 | 3 | 1.46 s, 0.998 / 0.994 | 1.22 s, 0.987 / 0.961 | 1.69 s, 0.999 / 0.998 |
| cms40b-e | 3 | 1.48 s, 0.981 / 0.957 | 1.23 s, 0.983 / 0.960 | 1.83 s, 0.986 / 0.968 |
| cms855i | 26 | 1.35 s, 0.968 / 0.857 | 1.14 s, 0.964 / 0.853 | 1.62 s, 0.968 / 0.857 |

The worst page (0.857) is a dense multi-column form whose fields OCR reads in a different order; the words are there.

### Load

The same page sent 8 times: one at a time 0.82–0.88 s each; 4 at once 0.93–1.02 s each (the next 4 queue behind them); 8 at once, likewise in two rounds of 4. Tika's 4 children scale almost linearly on this machine; more parallel requests than children only queue.

### The "nearly empty" text layer

Letters and digits per page in the text layers of all 165 CMS pages: 161 pages have 346 or more. The other four are in the 128-page booklet: three "Notes" pages (8–12: the page number and "Notes") and the blank back cover (0). OCR of those single pages took 0.27–0.29 s each and gave the same words ("60 Notes") or nothing. A scan whose text layer holds only a stamp such as "Page 1 of 3" has 7.

## What this settles

- **Switch:** a preset `ocr` in `docker/tika/tika-config.json`: `text-recognizers.enabled = true`, `pages.text = OCR`, `pages.render.dpi = 300`, `tesseract-ocr-parser.language = eng+deu`. The client calls `PUT tika/preset/ocr/xml`. `allowPerRequestConfig` stays off. No new endpoint, no second container.
- **Input:** option A, each page's one-page PDF. The answer has exactly one page div, read by `TikaPageTextReader.ReadPdf`.
- **DPI:** 300. 200 is about 17% faster but loses a little on small print.
- **Language** (review question 4): `eng+deu`. It costs about 20% per page on real forms (0.1–0.35 s), reads German correctly and English slightly better. All five Latin packs cost a further ~15% for languages not seen yet. One line in the config to change.
- **Rotation** (review question 5): nothing to turn on; the default segmentation mode already handles 90° and 180°.
- **Threshold** (review question 3): `MinTextLayerChars` = **20** letters and digits. It sends blank, page-number-only and stamp-only pages to OCR (cheap: 0.3 s for a page with little on it) and leaves every real text page alone.
- **Time per page:** 0.4–1.9 s, at most 2 s seen. Tika's 60 s task timeout and a 90 s client timeout leave a wide margin; a 500-page scan takes about 12–15 minutes on one worker slot, which the stage's batches (a third of the lease each) handle.
- **Errors:** a missing preset is a 404. That is a deployment error, not a property of the page, so `TikaOcr` throws `HttpRequestException` (status 404) and the stage is retried and then fails the job visibly, instead of storing `""` for every page as it would for a 422.

Not measured: real scanned documents (none without personal data were at hand), handwriting, Japanese, memory per child under OCR, and a page large enough to hit the timeout.
