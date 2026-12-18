# MOCK-1: Mock splitter writes valid PDF and PNG renditions

**PLAN item:** Roadmap §1 "Desktop client (first usable version)", MOCK-1. **Status:** approved by the user (no packages, 2026-12-17); done, verified live.

**Goal:** Every rendition `MockDocumentSplitter` produces is a real file. Each page's viewing copy is a valid single-page PDF that any PDF reader (and pdf.js in UI-3) opens. Each preview and thumbnail is a valid PNG. So ASM-1 and the UI-3 viewer can be built and checked before the real splitter (ING-1) exists.

**Decisions already made (don't revisit):**
- **No new packages.** The PDF and the PNGs are written by hand with the BCL:
  - zlib compression comes from `System.IO.Compression.ZLibStream`.
  - CRC-32 is a small hand-written class (`System.IO.Hashing` would need approval). It is checked against the known CRC of the `IEND` chunk type, `0xAE426082`.
- **Unchanged behavior:**
  - Still 2 pages per upload (`PageCount = 2`), whatever the file.
  - The same `SyntheticText` per page.
  - `ImageExtension` stays `.png`.
  - The splitter still ignores the uploaded bytes: it doesn't cut real pages out of the upload. That is ING-1.
  - `IDocumentSplitter`, `PageRenditions` and `DocumentIngestionService` don't change.
- **New pure helpers** in `src/Scrinium.Ingestion/Rendering/` (public static, tested directly, no mocks):
  - **`SyntheticPdf.CreatePage(IReadOnlyList<string> lines)`** returns `byte[]`. It writes a PDF 1.4 file with one A4 page (595 × 842 pt): catalog, pages, page, content stream, and the Helvetica Type1 standard font (WinAnsiEncoding, nothing embedded). It then writes a cross-reference table with the true byte offset of every object, a trailer with `/Size` and `/Root`, `startxref` and `%%EOF`.
    - Each line is drawn as text with `BT … Tj … ET`, top-down from the upper left. The content stream is left uncompressed, so tests can read it.
    - **Text safety:** one escaping function handles string literals. It escapes `\`, `(` and `)`, and replaces any character outside printable ASCII (0x20–0x7E) with `?`. A file name never breaks the PDF.
    - All text goes through that function. The structural parts are fixed ASCII written through one small writer that tracks byte offsets. No hand-counted offsets.
  - **`SyntheticPng.Create(int width, int height, byte red, byte green, byte blue)`** returns `byte[]`. It writes the PNG signature, then `IHDR` (8-bit RGB, color type 2, no interlace), then one `IDAT` (each scanline is filter byte 0 followed by RGB, zlib-compressed), then `IEND`, each chunk with its CRC.
    - The image is a solid fill with a 2-pixel border in a darker shade, so a thumbnail is visible on a white list background.
    - Width and height must be 1..4096; otherwise it throws `ArgumentOutOfRangeException`.
  - **`Crc32.Compute(ReadOnlySpan<byte>)`** returns `uint`, the standard CRC-32 (polynomial 0xEDB88320, as PNG requires).
- **What the mock draws:**
  - **Page PDF.** The lines are: the file name; "Page {n} of 2"; "Synthetic page from MockDocumentSplitter (no real rendering yet)."
  - **Preview:** a 600 × 848 PNG.
  - **Thumbnail:** a 150 × 212 PNG.

    Both have A4 proportions. The fill color comes from the page index (page 1 light blue, page 2 light green), so flipping pages visibly changes the image.
  - Each `Open…Async` returns a new read-only `MemoryStream` over bytes built once per page.

**Done when:**
- **`Crc32Tests`:**
  - The `IEND` type bytes give `0xAE426082`.
  - `"123456789"` gives `0xCBF43926`.
  - Empty input gives `0`.
- **`SyntheticPngTests`**, which read the bytes back without an imaging library:
  - The signature is correct.
  - `IHDR` holds the asked width and height, bit depth 8 and color type 2.
  - Every chunk's CRC matches.
  - `IDAT` decompresses (`ZLibStream`) to `height × (1 + width × 3)` bytes. Every scanline starts with filter 0, a corner pixel has the border color, and the center pixel has the fill color.
  - The file ends with `IEND`.
  - Edge cases: a 1 × 1 image, and widths/heights of 0, -1 and 4097, which throw.
- **`SyntheticPdfTests`:**
  - The file starts with `%PDF-1.4` and ends with `%%EOF`.
  - `startxref` points at the `xref` keyword.
  - Every in-use xref entry's offset points at `<n> 0 obj`, and `/Size` matches the number of entries.
  - The page tree has `/Count 1` and a `/MediaBox [0 0 595 842]`.
  - The content stream's `/Length` equals its real byte length.
  - Each line appears as a `(…) Tj` string.
  - A line containing `(`, `)`, `\` and `ü` comes out as `\(`, `\)`, `\\` and `?`, and the offsets still check out.
  - An empty list of lines still gives a valid page.
- **`MockDocumentSplitterTests`** (extended):
  - Two pages.
  - Each page's `OpenPageAsync` stream is a PDF that passes the same structure check and contains its "Page n of 2" line.
  - Preview and thumbnail are PNGs of 600 × 848 and 150 × 212.
  - The two pages' previews differ.
  - Opening a rendition twice gives two independent streams with equal bytes.
  - The existing `SyntheticText` test still passes.
- The PDF structure check is one test helper (`PdfStructure.Assert…` in `tests/Scrinium.Ingestion.Tests/`), shared by the two PDF test classes. It is not copied.
- **Live check** (the agent, with the dev stack and API running):
  1. Upload a file with `docker/e2e-smoke.ps1`, or with the desktop client.
  2. Fetch that page's page rendition from SeaweedFS (its key is `RenditionKeys.For(sourceFileId, 0, Page)`) and save it to the scratchpad.
  3. Check that a PDF reader (e.g. the browser) opens it, and that the PNG preview opens as an image. If the agent can't open them itself, it says so and the user checks by eye.

  Until then the PLAN item stays `(implemented, unverified)`.
- Definition of done in AGENTS.md passes.

**Files:**
- `src/Scrinium.Ingestion/MockDocumentSplitter.cs`
- New in `src/Scrinium.Ingestion/Rendering/`: `SyntheticPdf.cs`, `SyntheticPng.cs`, `Crc32.cs`
- `tests/Scrinium.Ingestion.Tests/`: `MockDocumentSplitterTests.cs`, plus new `Crc32Tests.cs`, `SyntheticPngTests.cs`, `SyntheticPdfTests.cs` and `PdfStructure.cs`
- Copy the style of `tests/Scrinium.Core.Tests/UploadValidatorTests.cs`: pure logic, no mocks.
- `PLAN.md`

**Out of scope:**
- Reading the uploaded file, counting real pages, or cutting real pages out of the upload (ING-1).
- Re-rendering or migrating renditions already stored with the old placeholder bytes. Only new uploads get valid files.
- The API endpoints that serve renditions (ASM-1) and the viewer (UI-3).
- Fonts beyond the standard Helvetica, compression of the PDF content stream, JPEG output, and drawing anything but solid PNGs.
- New packages.