# ING-13: Cut PDF pages with PDFium

**PLAN item:** Backlog §3, ING-13. **Status:** done 2026-12-30 (see docs/HISTORY.md). Written 2026-12-25; the user asked for it to be implemented on 2026-12-30, with the proposed decisions unchanged. Measurements: `docs/benchmarks/ING-12.md`.

**Goal:** A PDF's page PDFs are cut by PDFium instead of PDFsharp. Complex files split much faster, and a PDF that PDFium can read is no longer refused because PDFsharp can't.

**What exists:** `PdfPageRenderer` counts and renders pages with PDFium (through PDFtoImage) and cuts them with PDFsharp. On the 128-page booklet the cutting took 2.5 s with PDFsharp and 0.15–0.19 s with PDFium. A PDF with a broken cross-reference table is rejected as damaged only because of PDFsharp.

## Decisions

1. **PDFium, not QPDF** (changes the "Rendering libraries" decision of 2026-12-20 for cutting only).
   - QPDF was only slightly faster (0.13 s).
   - It would be a second native parser of untrusted files, to ship and patch on every platform. Its releases 12.4.3 and 12.4.4 fix about a dozen security issues ([release notes](https://qpdf.readthedocs.io/en/stable/release-notes.html)).
   - PDFium is already in the `render` child process and already reads the same file.
2. **Called directly:** PDFtoImage has no function for cutting pages, so a small internal class calls `pdfium` from the `bblanchon.PDFium.*` packages we already ship. No new package.
3. **Only in the `render` child process,** which has a time limit and whose crash can't take the worker down. PDFium isn't thread-safe, so all calls stay on one thread.
4. **No fallback to PDFsharp.** One path is easier to test. A page PDFium can't cut rejects the file with `DamagedPdfMessage`, as today.
5. **PDFsharp stays** for image and TIFF pages, the OCR text layer and joining pages (ASM-2).
6. **Accepted costs:** simple files with very many pages cut more slowly (2,000 generated text pages: 0.8 s instead of 0.2 s; their thumbnails take 8.6 s). Native calls need `AllowUnsafeBlocks` in `Scrinium.Ingestion.csproj`.

## Changes

1. **`Rendering/PdfiumNative.cs`** (new, internal): `LibraryImport` declarations for only what is needed (`FPDF_InitLibrary`, `FPDF_LoadMemDocument64`, `FPDF_CloseDocument`, `FPDF_CreateNewDocument`, `FPDF_ImportPagesByIndex`, `FPDF_SaveAsCopy`, `FPDF_GetLastError`). Documents are `SafeHandle`s.
2. **`Rendering/PdfPageCutter.cs`** (new, sealed, `IDisposable`): opens the document once, keeps its bytes pinned until it is closed, and returns one page as a PDF. The write callback never lets an exception cross into native code: it keeps the exception, returns 0, and the cutter throws it afterwards.
3. **`PdfPageRenderer.CreatePagePdf`** uses the cutter, opened on first use. Its PDFsharp import goes.
4. **Docs:** the "Rendering libraries" and D19 rows in `docs/ARCHITECTURE.md`, `INGESTION.md` §5, the class summary of `PdfPageRenderer`. Check that `third-party/` still describes how PDFium is used.

## Done when

- **`PdfPageRendererTests`,** on synthetic PDFs:
  - each cut page has one page, and the text and size of its original page;
  - a rotated page, a cropped page, and a page that inherits its size, rotation and resources from the page tree look the same as the original when rendered;
  - links and form fields are kept, and a filled form field still shows its value;
  - a PDF with a broken cross-reference table is split (rejected today);
  - a PDF locked only against editing is split, as today; one that needs a password is rejected with `PasswordProtectedMessage`;
  - truncated and damaged PDFs keep their messages (existing tests unchanged);
  - cutting pages out of order and after rendering works.
- **`OcrTextLayerTests`:** a layer can be written into a page cut by PDFium, rotated and cropped pages included.
- **Container test:** Tika reads a cut page by OCR, and `RealSplitterStorageTests` passes.
- `dotnet run --project src/Scrinium.DocumentGenerator -- benchmark-renditions samples` is run again. The new table goes into `docs/benchmarks/ING-1.md`, and no real sample passes D19's limit of 3× the original's size.
- The split is run once on Linux, where the native library has another name (the container or VM the user tests with). If that isn't possible, the item stays open as `(implemented, unverified)`.
- Definition of done in AGENTS.md passes, container tests included.

**Files:** `src/Scrinium.Ingestion/Rendering/` (`PdfPageRenderer.cs` and the two new files), `Scrinium.Ingestion.csproj`; tests as above.

**Out of scope:** rendering thumbnails without PDFtoImage, upgrading PDFium, reading text with PDFium instead of Tika, removing PDFsharp.

## Decided during build

- **One gate for PDFium per process** (`PdfiumNative.Gate`). The child process uses one thread, but the tests run in parallel in one process, and PDFtoImage's own lock doesn't cover our calls. `PdfPageRenderer` holds the gate around its PDFtoImage calls too. In the child nothing ever waits for it.
- **`PdfiumDocumentHandle`** (the `SafeHandle`) has a file of its own, as the conventions ask.
- **`PdfPageCutter.CutPage` writes to a `Stream`,** so a test can make the write fail inside PDFium's callback.
- **The Linux run** used the Tika image as a plain Linux with glibc: `Scrinium.Processing` published self-contained for linux-x64, `render` on three samples.