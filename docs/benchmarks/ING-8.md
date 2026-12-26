# ING-8: which barcode library

Spike of 2026-12-26 on the dev machine (Windows, 32 logical processors), repeated in a Linux container. The harness was a throwaway project outside the repo. **All pages with barcodes were generated; no real scans with barcodes have been tested.**

**Result:** ZXingCpp, reading at 300 DPI, turning tilted pages first, with a filter for overlapping results and ITF limited to ITF-14. Approved by the user 2026-12-26; the spec is [tasks/ING-8.md](../tasks/ING-8.md).

## Candidates

| | ZXingCpp 0.5.4 | ZXing.Net 0.16.11 |
|---|---|---|
| License (package metadata) | Apache-2.0 | Apache-2.0 |
| Kind | .NET wrapper of the native zxing-cpp 3.2.0 | managed code |
| Dependencies | none | none |
| Platforms | natives for Windows (x86, x64, arm64), Linux and macOS (x64, arm64) | any |
| Known vulnerabilities | none | none |

Not tested: commercial readers (Dynamsoft starts at $1,499 a year; Accusoft charges per CPU), since the free one is good enough to continue. ZBar was left out without a test (LGPL).

## Method

- A4 pages with text and one barcode: Code 128, Code 39, ITF (14 digits), EAN-13, QR, DataMatrix, PDF417.
- Two sizes. Module (narrowest bar) of the small size: 0.25 mm (Code 128, Code 39, ITF, PDF417), 0.264 mm (EAN-13), 0.35 mm (DataMatrix), 0.42 mm (QR).
- 100, 150, 200 and 300 DPI. Ten conditions: clean, tilted 2, 5, 10 and 20 degrees, 1-bit fax, sideways, noisy with strong JPEG compression, faded, blurred. Two pages per combination, 1,120 in all.
- Both libraries looked for these seven types only, for several codes per page, with their "try harder" and rotation options on.
- "Straightened" is ING-10's `PageStraightener` run before ZXingCpp.

## Codes found

| Pages | ZXingCpp | ZXing.Net |
|---|---:|---:|
| all | 866/1,120 (77%) | 652/1,120 (58%) |
| 300 DPI, normal size | 130/140 (93%) | 97/140 (69%) |
| 300 DPI, small | 126/140 (90%) | 94/140 (67%) |
| 200 DPI, normal size | 130/140 (93%) | 105/140 (75%) |
| 200 DPI, small | 118/140 (84%) | 83/140 (59%) |
| 150 DPI, small | 107/140 (76%) | 69/140 (49%) |
| 100 DPI, small | 25/140 (18%) | 18/140 (13%) |
| seven codes on one page (40 pages) | 279/280 | 240/280 |

By condition, at 300 DPI (28 pages each):

| Condition | ZXingCpp | ZXingCpp, straightened | ZXing.Net |
|---|---:|---:|---:|
| clean, faded, fax, noisy, sideways | 28 each | – | 24, 23, 24, 12, 19 |
| blurred | 26 | – | 17 |
| tilted 2 or 5 degrees | 28 each | 28 each | 24 each |
| tilted 10 degrees | 24 | 28 | 20 |
| tilted 20 degrees | 10 | 27 | 4 |

- **ZXing.Net never found a DataMatrix code on a whole page** (0 of 80 at 200 DPI and more). It read all 10 of 10 when the image was cropped to the symbol, so the symbols are valid.
- **Tilt is ZXingCpp's weak spot, and ING-10 already has the cure.** The 1D codes and PDF417 suffer; QR and DataMatrix don't.

## Wrong values

A missed code is a gap; an invented one could split a batch or, with use (3), set access wrongly.

| | ZXingCpp | ZXing.Net |
|---|---:|---:|
| 315 pages without a barcode, gray and 1-bit | **0** (also 0 with every format on) | 15 |
| the 1,120 pages with a code | 25 | 79 |

The 315 pages are the 165 pages of the public CMS PDFs, and 150 generated pages with stripes, grids and random dots.

ZXingCpp's wrong values on pages with a code are:
- **ITF:** part of the number, read from a few scan lines across a tilted code. ITF has no fixed length and no required check digit.
- **EAN-13:** a few digits wrong with a check digit that still fits. One had 12 scan lines behind it, so `MinLineCount` alone doesn't stop these.
- **PDF417:** garbage text, seen on tilted and noisy pages.

They mostly appear beside the right value, so a filter helps: of results within 8 mm of each other, keep the one with the most scan lines, then the largest. On another 560 pages at 200 and 300 DPI:

| Strategy | Found | Tilted 10–20 degrees | Wrong values |
|---|---:|---:|---:|
| page as it is | 500 | 68/112 | 12 |
| with the filter | 500 | 68/112 | 3 |
| **straightened page, with the filter** | 537 | 106/112 | **0** |
| page as it is, then straightened if nothing was found; filter | 544 | 105/112 | 3 |

0 in 560 is not a guarantee. Anything that acts on a value (uses (2) and (3)) must also match a configured type and pattern. Prefer Code 128, QR or DataMatrix for separator sheets: none of them gave a wrong value with ZXingCpp in any run.

## Cost per page

300 DPI, one page at a time:

| | Windows | Linux container |
|---|---:|---:|
| ZXingCpp, no code on the page | 94 ms | 58 ms |
| ZXingCpp, with a code | 137 ms | 88 ms |
| ZXingCpp, every format, no code | 111 ms | – |
| ZXing.Net, no code | 259 ms | 291 ms |
| ZXing.Net, with a code | 301 ms | 349 ms |
| Rendering the page at 300 DPI | 67–78 ms | – |
| `PageStraightener` | 430–480 ms | – |

- OCR takes 0.7–0.8 s a page with four at once (`ING-12.md`), so reading barcodes adds roughly a tenth of that. A PDF that already has text needs the render as well, about 0.17 s a page in all.
- Straightening every page would cost more than reading it; see the next section.
- ZXing.Net allocates 88–97 MB of managed memory per page; ZXingCpp next to none.
- The package's claim of 5–50 times faster than ZXing.Net wasn't seen here: it was 2–3 times on Windows and 4–5 times on Linux.
- ZXingCpp found the same number of codes on Linux as on Windows (434 of 560 in the one-page-per-combination run).

## When to straighten

480 more pages at 200 and 300 DPI, without ITF, all with the filter:

| Rule | Pages turned | Found | Wrong values |
|---|---:|---:|---:|
| never | 0 | 429 | 0 |
| **tilted 5 degrees or more: turn the gray page** | 144 | **466** | **0** |
| the same, cleaned to black and white first | 144 | 460 | 0 |
| always clean and turn | 480 | 459 | 0 |

- Limits of 2, 3 and 8 degrees gave the same number found as 5.
- `SkewEstimator.Measure` works on the page without cleaning: 99% of the angles were within 0.1 degrees. Dark backgrounds weren't tested.
- Medians at 300 DPI: measure 88 ms, turn 256 ms, clean 90 ms. So an upright page costs 88 ms more, not 430.

## More types, and positions

800 pages at 200 and 300 DPI: 20 types, 40 pages each, all conditions, tilted pages turned from 5 degrees, with the overlap filter.

| Type | Found of 40 | | Type | Found of 40 |
|---|---:|---|---|---:|
| Code 128 | 39 | | Codabar | 35 |
| Code 39 | 37 | | Code 93 | 38 |
| EAN-13 | 39 | | DataBar Omni, Limited, Expanded | 39 each |
| EAN-8 | 39 | | Aztec | 38 |
| UPC-A | 39 | | Micro QR | 38 |
| UPC-E | 38 | | rMQR | 39 |
| QR | 39 | | MicroPDF417 | 37 |
| DataMatrix, PDF417 | 40 each | | MaxiCode, ITF-14 | 0 (see below) |

- **No wrong values** with the narrow set, the wide set, or every type on. Every type was also on for the 315 pages without barcodes, which gave none either.
- **Micro QR, rMQR and MicroPDF417 come with QR and PDF417** in ZXingCpp.
- **MaxiCode:** not read. Whether the drawing or the reader is at fault wasn't settled, so it counts as untested.
- **ITF-14:** the 0 comes from how it was drawn. Drawn as plain ITF, 195 of 200 were read. ZXingCpp's `ITF14` format doesn't restrict anything: it also returned codes with a wrong check digit (195 of 200), with 10 digits (196 of 200), and once a two-digit fragment. Every wrong ITF value in this spike had fewer than 14 digits, so checking the length and the check digit ourselves would have stopped them all.

**Positions.** Largest distance in mm from a corner of the drawn code to the nearest corner reported, turned back for pages that were read turned:

| | Median | Worst |
|---|---:|---:|
| QR, Micro QR, rMQR, DataMatrix, MicroPDF417, Aztec | 0–0.2 | 0.5 |
| PDF417 | 0.1–0.3 | 8.8 |
| 1D, except DataBar Expanded | 0.4–1.8 | 10.8 |
| DataBar Expanded | 3.3–6.1 | 8.5 |

2D positions are exact enough to draw. A 1D position can be some millimetres off a corner, because the reader reports the scan lines it used, not the whole height of the bars. An outline on the page needs some padding.

## Risks

- **Native code reading untrusted uploads.** A crash takes the process down, so run it in the `render` child process, as PDFium does.
- The wrapper is still 0.x: pin the version and keep it behind our own interface.

## Still open

- Test real scans with barcodes: stamps, labels, low toner, handwriting across the code.
- Which types are on by default: the spec proposes all that were tested, with ITF limited to ITF-14.
