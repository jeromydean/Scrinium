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