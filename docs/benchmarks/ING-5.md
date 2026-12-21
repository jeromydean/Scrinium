# ING-5: Tika spike

Run 2026-12-21 against `apache/tika:3.4.0.0-full` (Tika 3.4.0, the newest 3.x `-full` tag; pulled with Podman, 938 MB), started with `docker/tika/tika-config.xml` as in `docker-compose.yml`, on the dev machine. Gotenberg's ExifTool route was measured on `gotenberg/gotenberg:8.40.0`. Files: the six public CMS PDFs in `samples/` (git-ignored); synthetic files from `SyntheticPdf`, `SyntheticOfficeFiles` and `SyntheticGeoImages` (a TIFF and a JPEG with EXIF GPS tags, written by hand), PDFs changed with PDFsharp (an Info dictionary, encryption, an attached file, an attached PDF); a PNG. Each file was sent with curl as the raw body of `PUT /meta` (`Accept: application/json`) and `PUT /tika`, with its canonical `Content-Type` and `X-Tika-OCRskipOcr: true`.

## Results

| Case | `/meta` | `/tika` | Result |
|---|---:|---:|---|
| Synthetic PDF, 3 pages | 200, 0.01 s | 200, 0.01 s | 3 top-level page divs, each holding its page's lines |
| Synthetic PDF with an Info dictionary (title, author, subject, keywords, creator) | 200, 0.03 s | 200, 0.01 s | See "Metadata keys" |
| `10050-medicare-and-you.pdf`, 3.6 MB, 128 pages | 200, 0.77 s | 200, 0.37 s | 128 page divs = `xmpTPg:NPages` = splitter count; 227 link annotations inside pages |
| The other five CMS forms (2–26 pages, AcroForm fields) | 200, 0.03–0.09 s | 200, 0.02–0.08 s | Page divs = page count; field values in one `div class="acroform"` after the last page |
| PDF with an attached text file | – | 200 | `<div class="embedded"/>` after the pages, the attachment's text as body-level siblings after it |
| PDF with an attached 3-page PDF | – | 200 | **5** top-level page divs: the attachment's 3 pages follow the `embedded` marker. With `X-Tika-Skip-Embedded: true`: 2 |
| PDF encrypted with an owner password only | 200 | 200 | Read normally (`pdf:encrypted` = true) |
| PDF that needs a user password | **422**, 0.01 s | **422** | Empty body |
| Truncated PDF (first half of the 3-page PDF) | **200** | **200** | PDFBox recovers: 2 page divs (page 1 with text, page 2 empty) |
| PNG bytes declared `application/pdf` | 422 | 422 | – |
| DOCX declared `application/pdf` | 422 | 422 | Tika uses the declared type to pick the parser |
| Empty body declared `application/pdf` | 422 | 422 | – |
| Random bytes declared `application/octet-stream` | 200 | 200 | `EmptyParser`, no metadata, no pages |
| DOCX, XLSX, PPTX, ODT, ODS, ODP, RTF, TXT | 200, 0.01–0.16 s | 200, 0.01–0.03 s | Office XHTML has no page divs (as expected: Office files have no pages of their own) |
| DOCX with core properties | 200 | – | `dc:title`, `dc:creator`, `meta:keyword`, `dcterms:created` (a `+02:00` value comes back as UTC `Z`) |
| JPEG and TIFF with GPS EXIF | 200, 0.03–0.08 s | 200 | `geo:lat`, `geo:long`, `GPS:GPS Latitude`, … plus the temporary copy's `File Name`, `File Size`, `File Modified Date` |
| PNG | 200 | 200 | Image properties only |
| A parse that runs past `taskTimeoutMillis` (set to 200 ms for this case, on the 3.6 MB PDF) | – | **connection dropped** | Tika kills and restarts the child process; curl got `100 Continue` and then nothing. The next request during the restart was refused; one 5 s later answered 200 |
| Any route not in `<endpoints>` (`/rmeta`, `/detect/stream`) | 404 | | – |
| Server start | | | `/version` answers 2 s after the container starts |

Requests with `Accept: text/html` return HTML with named entities (`&ldquo;`, `&rsquo;`, `&sect;`), which isn't XML. `Accept: text/xml` returns XML with characters as UTF-8, but it declares `version="1.1"` and may contain `&#0;` (the empty title of a PDF without one). `application/xml` and `application/xhtml+xml` are refused (406).

### Metadata keys

PDF with an Info dictionary and XMP (PDFsharp; the CMS files have the same shape):

- `dc:title`, also as `dc:title:x-default`, `xmp:dc:title`, `xmp:dc:title:x-default`, `pdf:docinfo:title`.
- `dc:creator`, also as `xmp:dc:creator`, `pdf:docinfo:creator`.
- Info Subject: `dc:description` (and `:x-default`, `xmp:dc:description…`), `pdf:docinfo:subject`, **and as an item of `dc:subject`**.
- Info Keywords: `meta:keyword` (one string, as written), `pdf:docinfo:keywords`, `xmp:pdf:Keywords`, and as an item of `dc:subject`. When XMP lists the keywords (the CMS files), `dc:subject` also holds each keyword and `xmp:dc:subject` repeats them.
- `xmp:CreatorTool`, also `pdf:docinfo:creator_tool`. `pdf:producer`, also `pdf:docinfo:producer`, `xmp:pdf:Producer`.
- Dates: `dcterms:created` / `dcterms:modified`, ISO 8601 UTC (`2023-11-22T20:19:07Z`); repeated as `pdf:docinfo:created/modified`, `xmp:CreateDate`, `xmp:ModifyDate`, `xmp:MetadataDate`. PDFsharp's empty creation date comes out as `0000-12-30T05:00:00Z`.
- Parse statistics: `pdf:charsPerPage`, `pdf:unmappedUnicodeCharsPerPage`, `pdf:totalUnmappedUnicodeChars`, `pdf:overallPercentageUnmappedUnicodeChars`, `pdf:ocrPageCount`, `pdf:annotationTypes` (random ids), `access_permission:*`, `X-TIKA:Parsed-By(-Full-Set)`, `Content-Type`, `Content-Type-Override`, `Content-Length`, `dc:format`.

DOCX: `dc:subject` holds the Subject **and** the keyword string; `meta:keyword` the keyword string; `dc:description` the **Comments** (not the Subject, unlike PDF); `meta:last-author`.

The JSON object's key order is Tika's internal order, not the file's.

### Gotenberg's ExifTool route (`POST /forms/pdfengines/metadata/read`)

200 for every PDF in 0.07–0.20 s, the truncated one included. Compared with Tika, ExifTool adds only XMP edit history (`HistoryAction`, `HistoryWhen`, …), Adobe usage rights (`FormUsageRights`, `SigningAuthority`, `SigningDate`), font "slug" data and `Linearized`. It splits keywords at spaces when there is no separator ("Medicare & You 2027" → four keywords), which is worse than Tika's single string. It reads only PDFs.

## What this settles

- **ExifTool: not called** (review question 2). It finds nothing Tika misses that matters for search or display.
- **Errors.** 422 means "can't parse": a PDF that needs a password, bytes that aren't the declared type, an empty file. No 415 was seen; another 4xx stays `ExtractionFailedException`. A damaged PDF is **not** a 422: Tika returns what it recovered, so the Extract stage's page-count check (ING-5b) is what keeps text off the wrong sheets. The container test uses a password-protected PDF for the `null` case instead of the truncated one.
- **A parse timeout drops the connection**, so the client sees an `HttpRequestException`, like a network error. To keep a hostile file from being parsed up to 4 times per stage attempt (20 in all), the client sends each request once (`HttpResilience.DisableRetry`, as Gotenberg's) and leaves retrying to the stage. Changed from the spec, which planned HTTP retries.
- **Timeouts.** `taskTimeoutMillis` = 60 s; client `Http:Resilience:Extraction` = 90 s per attempt and in total (one attempt). The slowest case was 0.77 s for 3.6 MB; 60 s leaves room for a 50 MB file. Two calls per file fit the 10-minute lease.
- **Attachments.** Every request sends `X-Tika-Skip-Embedded: true`. As a second guard, the page reader stops at the first body-level `div class="embedded"`. The spec's assumption that attachment text sits *inside* a nested embedded div was wrong for PDFs.
- **Page text.** `Accept: text/xml`, not `text/html`. The reader skips the XML 1.1 declaration and reads with `CheckCharacters = false`, and control characters are removed from the text. Link annotations (inside pages) are left out. Form-field values and the outline come after the last page and belong to no page, so they are left out too.
- **Content type.** Tika picks the parser from the declared `Content-Type` and does not re-check the bytes. The pipeline sends the type the API verified by signature, so this is safe.
- **Mapping corrections.** `dc:subject` mixes the Subject and the keywords in both PDF and Office files, and `dc:description` is the Subject in a PDF but the Comments in Office. So: keywords come from `meta:keyword` only (split at `,` and `;`), and the subject comes from `pdf:docinfo:subject` or else from the `dc:subject` value that isn't the keyword string. Values Tika repeats (`pdf:docinfo:*`, `xmp:*`, `*:x-default`, `dc:subject`, `dc:description`) are dropped when equal to another kept value. The drop list adds `Content-Type-Override`, `dc:format`, the other unmapped-Unicode statistics, `pdf:ocrPageCount`, `pdf:annotationTypes`, and the images' `File Name`, `File Size`, `File Modified Date` (they describe Tika's temporary copy).
- **Location.** `geo:lat`/`geo:long` become `geo.lat`/`geo.long` (caught by the new `geo` rule); `GPS:GPS Latitude` becomes `gps.gps_latitude` (caught by the `gps` prefix). No other location key was seen.
- **Image tag** (review question 1): `3.4.0.0-full`, the newest 3.x. Tika 4.x images exist (`4.3.0-full` was the newest stable tag on 2026-12-21); moving to 4.x is a separate decision for the user.

## Not measured

Memory per parse; a real 50 MB PDF; PDFs with scanned pages only (ING-3's spike); password-protected Office files (CONV-1 rejects them before extraction); many requests at once.

## Re-run on Tika 4.3.0 (OPS-6)

Run 2026-12-21 against `apache/tika:4.3.0-full` (Tika 4.3.0, the newest stable 4.x; `4.3.0-1-full` is the same image digest; 1.46 GB; Ubuntu 26.04, Java 25), started with `docker/tika/tika-config.json`, side by side with the 3.x container on the same machine. Same files as above (the synthetic ones rebuilt with the same builders, the six CMS PDFs), plus a PDF whose only page is a PNG picture of text and that PNG on its own. Each was sent with curl to both versions.

### What changed

| Area | 3.4.0 | 4.3.0 | What Scrinium does now |
|---|---|---|---|
| Config file | XML (`tika-config.xml`) | JSON only; the XML file fails to start the server | `docker/tika/tika-config.json` with the same settings: `server.endpoints`, `pipes.forkedJvmArgs`, `parse-context.timeout-limits.totalTaskTimeoutMillis` |
| OCR and attachments | `X-Tika-OCRskipOcr` / `X-Tika-Skip-Embedded` headers per request | No `X-Tika-*` request headers at all. With the headers sent, the PNG and the scanned page came back with their OCR text and the attached PDF's 3 pages followed the `embedded` marker | Server config: `parse-context.text-recognizers.enabled = false` and `parse-context.skip-embedded-document-selector`. Then: PNG no text, scanned page one empty page div, attached PDF 2 page divs and no `embedded` marker. The client sends no headers |
| Page text route | `PUT /tika` with `Accept: text/xml` | `PUT /tika` gives only `text/plain` (406 for `text/xml`, `text/html`, `application/xml`); XHTML is at `PUT /tika/xml` (`text/xml`) and `/tika/html` | `TikaExtractor.ContentPath` = `tika/xml` |
| XML shape | `<?xml version="1.1"?>`, `<title>&#0;</title>` | No declaration, `<title></title>`; the same top-level page divs, the same `<p>` per page, acroform after the last page | `TikaPageTextReader` unchanged (still tolerates the 3.x quirks) |
| Can't parse (password PDF, empty body) | 422 on both routes | `tika/xml`: 422. `meta`: **200** with `tk:exception:container-exception` (a Java stack trace) and a few `tk:*` keys | `TikaExtractor.ExtractAsync` treats that key like a 422: empty metadata, a warning with the trace's first line |
| Bytes that aren't the declared type (PNG, JPEG, DOCX sent as `application/pdf`) | 422: the declared type picked the parser | **200**: Tika detects the real type from the bytes (`tk:content-type-magic-detected`) and parses that; `Content-Type` in the answer names it | `TikaPageTextReader.ReadPdf` returns `null` when the XHTML's `<meta name="Content-Type">` isn't `application/pdf`. Metadata of such a file is kept (the pipeline only sends types the API verified, so this can't happen there) |
| Parse timeout | Connection dropped, child restarted, the next request refused for a few seconds | **503** with `{"status":"TIMEOUT",…}` after `totalTaskTimeoutMillis`; the next request answered 200 at once | Unchanged: a 5xx is an `HttpRequestException` and the stage retries. Each request is still sent once |
| Child processes | One forked child | A pool of children sized by cores (`numClients` = 4 on the 32-core dev machine), each with `-Xmx1g` | Documented in `docker/README.md`; budget about 1 GB per child |
| Blocked routes | 404 | 404 (`/rmeta`, `/detect/stream`) | – |

### Metadata keys

The keys `TikaMetadataMapper` reads are unchanged: `dc:title`, `dc:creator`, `dc:subject`, `dc:description`, `meta:keyword`, `pdf:docinfo:subject`, `dcterms:created`/`modified`, `xmp:CreatorTool`, `xmpTPg:NPages`, `pdf:encrypted`. The DOCX gives the same values (`dcterms:created` still comes back as UTC `Z`). Renamed or new in 4.x (Tika ships the full list as `org/apache/tika/metadata/metadata-migration-3x-4x.json` in `tika-core`):

- Tika's bookkeeping moved from `X-TIKA:*` to `tk:*` (`tk:parsed-by`, `tk:parse-time-millis`, `tk:embedded-depth`, `tk:version-count`, `tk:content-type-magic-detected`, `tk:content-type-parser-override`, `tk:exception:*`); `Content-Type-Override` and `X-Parsed-By` are gone.
- `access_permission:*` → `access-permission:*`; camelCase PDF keys → kebab-case (`pdf:PDFVersion` → `pdf:pdf-version`, `pdf:charsPerPage` → `pdf:chars-per-page`, `pdf:docinfo:creator_tool` → `pdf:docinfo:creator-tool`, …). New: `pdf:eof-offsets`, `pdf:incremental-update-count`, `zip:detector-zip-file-opened`, `xmp:pdf:Keywords`.
- Image keys gained an `img:` prefix (`img:Exif IFD0:Make`, `img:GPS:GPS Latitude`); `geo:lat`/`geo:long` are unchanged. `img:GPS:*` normalizes to `img.gps.*`, which the `gps` rule of `FileMetadataPolicy` still drops. The temporary-copy keys (`File Name`, `File Size`, `File Modified Date`) are gone.
- **`language` is gone.** 4.x detects language with a metadata filter (`charsoup-metadata-filter`) that needs the parsed text, which `/meta` doesn't produce; adding the filter to the config gave no language on `/meta`. Nothing in Scrinium reads it yet; SEARCH-5 has to bring it back (follow-up in `PLAN.md`).

`TikaMetadataMapper` now drops the 4.x names (`tk:*`, `access-permission:*`, the kebab-case PDF counters, `pdf:eof-offsets`, `zip:detector-zip-file-opened`); the 3.x names were removed (development phase). After the mapper and the policy, the smoke test's 3-page PDF stores only file facts (`pdf.pdf-version`, `pdf.encrypted`, `pdf.has-xmp`, `xmptpg.npages`, …).

### Timing and page counts

| File | 3.4.0 `/meta`, `/tika` | 4.3.0 `/meta`, `/tika/xml` | Page divs (both) |
|---|---:|---:|---:|
| Synthetic PDF, 3 pages | 0.01 s, 0.01 s | 0.03 s (1.1 s on the first request after start), 0.01 s | 3 |
| `10050-medicare-and-you.pdf`, 128 pages | 0.66 s, 0.45 s | 1.94 s (first parse of that file), 0.53 s | 128 = `xmpTPg:NPages` |
| The other five CMS forms | 0.02–0.11 s | 0.03–0.11 s | 2–26, = page count |

Tesseract in the image: 5.5.0 (leptonica 1.86.0), language packs `deu eng fra ita jpn osd spa`, for ING-3.

`TikaExtractionTests` (10, including the new `ExtractPageTextsAsync_PageThatIsAPictureOfText_ReturnsAnEmptyTextBecauseOcrIsOff`) pass against 4.3.0 with no assertion changed; `e2e-smoke.ps1` and the live checks `page-text-search` and `result-row` pass on the reset dev stack.