# LIC-1: Stop shipping the GPL-licensed Liberation Sans fonts

**PLAN item:** Open issues & follow-ups, LIC-1. **Status:** approved by the user (2026-12-19, "implement LIC-1"), including the deletions

**Goal:** The desktop app no longer ships Liberation Sans 1.07.4 (GPL-2.0 with a font exception), so it carries no GPL obligations, and nothing it draws changes.

**Background (found in the license audit, 2026-12-18; read from the checked-in pdf.js 6.5.438):**
- `pdfjs/standard_fonts/` holds four `LiberationSans-{Regular,Bold,Italic,BoldItalic}.ttf` files (version 1.07.4, Red Hat's GPL-2.0 license with a font exception, `LICENSE_LIBERATION`). Shipping them in binary form needs their source or a written offer for it (GPL-2.0 §3), which we don't ship.
- **pdf.js never loads them in our viewer:**
  - `fetchStandardFontData` (`pdf.worker.mjs`) returns `null` before any fetch when `useSystemFonts` is on, unless the font is `Symbol` or `ZapfDingbats`. `viewer.js` doesn't set `useSystemFonts`, so it has pdf.js's browser default, `true`. VIEW-1's Node run saw the same: only `FoxitSymbol.pfb` was requested.
  - The only other user is `#loadXfaFonts`, which sets `useSystemFonts: false` but runs only for XFA forms. `viewer.js` doesn't set `enableXfa`, so it keeps the default, `false`.
- pdf.js's XFA tables (`LiberationSans*Widths`, `LiberationSans*Mapping`) are built for the 1.07.4 glyph order. Swapping in Liberation Sans 2.x (OFL-1.1) would put files in the app that it never uses, and they could draw wrong glyphs if XFA were ever turned on. That is why this spec deletes them instead of doing the 2.x swap the user first agreed to.

**Decisions already made (don't revisit):**
- Delete; don't replace with another font.
- `PdfAssetRequest` stays as it is. A `.ttf` request is still a well-formed request; if pdf.js ever asks for one, the file is missing, `PdfPageView` answers `assetFailed`, and pdf.js warns and falls back to a system font (VIEW-1's failure path).
- `viewer.js` options stay as they are (`useSystemFonts` and `enableXfa` keep pdf.js's defaults).

**Needs the user's approval (AGENTS.md "Ask first": deleting files):** approving this spec approves deleting these six files:
- `src/Scrinium.Desktop/Viewer/pdfjs/standard_fonts/LiberationSans-Regular.ttf`
- `src/Scrinium.Desktop/Viewer/pdfjs/standard_fonts/LiberationSans-Bold.ttf`
- `src/Scrinium.Desktop/Viewer/pdfjs/standard_fonts/LiberationSans-Italic.ttf`
- `src/Scrinium.Desktop/Viewer/pdfjs/standard_fonts/LiberationSans-BoldItalic.ttf`
- `src/Scrinium.Desktop/Viewer/pdfjs/standard_fonts/LICENSE_LIBERATION`
- `third-party/licenses/pdfjs-fonts-liberation.txt`

**Done when:**
- The six files are gone. `pdfjs/VERSION` says that `standard_fonts/` was copied from the zip except the four Liberation Sans files and their license, removed for LIC-1 because pdf.js never loads them here.
- `PdfPageViewTests.ViewerUri_Always_PointsAtTheShippedViewerPage` (or a new test next to it) also checks that the output's `pdfjs/standard_fonts/` has no `LiberationSans-*.ttf` and no `LICENSE_LIBERATION`, so a later pdf.js update can't bring them back unnoticed.
- `Scrinium.Desktop.Tests.ThirdPartyLicensesTests` no longer expects `licenses/pdfjs-fonts-liberation.txt`. That expectation goes because the file it checks is deleted on purpose, not to make a test pass.
- `third-party/README.md`: the Liberation Sans row and open item 1 are removed; Findings says the app ships no copyleft components and why Liberation Sans was removed.
- `PdfAssetRequestTests` keeps its `LiberationSans-Regular.ttf` case: it tests name parsing, not whether the file exists.
- Running it: the agent runs the UI live check (`search-and-open`, `thumbnails`) against the dev stack and confirms nothing regressed. The page drawing itself is unchanged, because the files were never loaded; WebView2's drawing can't be seen by the live check either way.
- `PLAN.md`: LIC-1 moved to `docs/HISTORY.md`; Current focus updated.
- Definition of done in AGENTS.md passes.

**Files:**
- `src/Scrinium.Desktop/Viewer/pdfjs/standard_fonts/` (deletions), `src/Scrinium.Desktop/Viewer/pdfjs/VERSION`
- `tests/Scrinium.Desktop.Tests/Viewer/PdfPageViewTests.cs`, `tests/Scrinium.Desktop.Tests/ThirdPartyLicensesTests.cs`
- `third-party/README.md`, `third-party/licenses/pdfjs-fonts-liberation.txt` (deletion)
- `PLAN.md`, `docs/HISTORY.md`

**Out of scope:**
- The Foxit fonts (BSD-3-Clause, still needed for Symbol and ZapfDingbats).
- Changing the pdf.js version or `viewer.js` options.
- Turning on XFA forms. If that's ever wanted, it needs its own decision about fonts.
- The SBOM (OPS-2) and keeping the inventory current (LIC-3).