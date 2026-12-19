# VIEW-1: Optional pdf.js assets for the page viewer

**PLAN item:** Roadmap §1 "Desktop client (first usable version)", VIEW-1. **Status:** approved by the user (2026-12-18): spec, download and the CSP change approved; checking option 1 (verified with ING-1). Changed by the user on 2026-12-19: checked before ING-1 with synthetic fixtures and a throwaway harness (see "Verification" at the end). Done.

**Goal:** The page viewer draws JPX (JPEG 2000) and JBIG2 images, and text that uses CJK CMaps or standard fonts that aren't embedded. pdf.js gets these assets from the app's files when it asks for them. The web page still makes no requests, and its security rules stay as UI-3 set them, apart from allowing WebAssembly.

**What pdf.js 6.5.438 actually does** (read from the checked-in `pdf.mjs` / `pdf.worker.mjs`; PLAN's wording is older):
- **One factory, not three.** `getDocument` takes a single `BinaryDataFactory` class. pdf.js runs `new BinaryDataFactory({ cMapUrl, standardFontDataUrl, wasmUrl })` and calls `fetch({ kind, filename })`, where `kind` is `"cMapUrl"`, `"standardFontDataUrl"` or `"wasmUrl"`. `fetch` returns a `Uint8Array`. `WasmFactory`, `StandardFontDataFactory` and `CMapReaderFactory` no longer exist.
- **With a custom factory, `useWorkerFetch` is false**, so the worker code (which runs on the page's own thread, see UI-3) asks the page through `FetchBinaryData`. That covers:
  - `openjpeg.wasm` (JPX)
  - `jbig2.wasm` (JBIG2)
  - `<name>.bcmap` CMaps (`cMapPacked` is true by default)
  - standard font files
- **ICC colour profiles (`qcms_bg.wasm`) can't be served this way.** pdf.js loads that file only when `useWorkerFetch` is true, and with a synchronous `fetchSync`. Without it, pdf.js converts ICC-based colours with its built-in conversion, so colours can be slightly off. Accepted (see Out of scope).
- **Standard fonts:** in a browser, `useSystemFonts` is true by default, so pdf.js asks only for `Symbol` and `ZapfDingbats`. It draws the other 12 base fonts with system fonts.
- **WebAssembly needs `'wasm-unsafe-eval'`** in the page's `script-src`. Today's CSP (`script-src 'self' blob:`) blocks `WebAssembly.instantiate`. pdf.js then falls back to `import(wasmUrl + "*_nowasm_fallback.js")`, which can't load here either.

**Decisions already made (don't revisit):**
- **Assets come on demand, through the existing message channel.** Nothing is sent in advance: 4 MB as base64 on every viewer start would cost time and memory for files most pages never need.
  - `viewer.js` passes its own `BinaryDataFactory` class to `getDocument` (`BinaryDataFactory: AppBinaryDataFactory`).
  - Its `fetch({ kind, filename })` posts `asset:<id>:<kind>:<filename>` through `invokeCSharpAction` and returns a promise for the answer.
  - `PdfPageView` answers with a script call: `scrinium.assetLoaded(id, base64)` or `scrinium.assetFailed(id)`.
  - `viewer.js` keeps answers in a `Map` by `kind` and `filename` for the life of the page, so each file crosses at most once. A failed file is not kept, so it is asked for again next time.
  - pdf.js gets a rejected promise on failure. It already handles that: no CJK text or font, or an image left out, with a `warn`. The page still draws.
- **The C# side never trusts the requested name.** `PdfAssetRequest` is a pure class in `Scrinium.Desktop/Viewer`. It parses `asset:<id>:<kind>:<filename>` and maps it to a file under `Viewer/pdfjs/`:
  - `cMapUrl` → `cmaps/`, `standardFontDataUrl` → `standard_fonts/`, `wasmUrl` → `wasm/`
  - any other `kind` is refused
  - `filename` must be one plain file name: no `/`, `\`, `..` or `:`, nothing that `Path.GetFileName` would change, and an extension of `.bcmap` (cmaps), `.pfb`/`.ttf` (standard fonts) or `.wasm` (wasm)
  - `id` is a positive integer
  - anything else → `null`. `PdfPageView` then answers `assetFailed(id)` when it could read the id, and otherwise ignores the message.
- **Files read by `PdfPageView`:**
  - read with `File.ReadAllBytesAsync`
  - refused over 16 MB (no asset in the release is near that)
  - a missing file or an `IOException` / `UnauthorizedAccessException` → `assetFailed`
  - `PdfPageScript` gains `AssetLoaded(int id, byte[] data)` and `AssetFailed(int id)`, built with `JsonSerializer` like the others.
- **CSP:** `script-src 'self' blob: 'wasm-unsafe-eval'`. This allows compiling WebAssembly only, not `eval` or `new Function`. `isEvalSupported: false` stays. Nothing else in the CSP changes (still no network origins), and nothing else from UI-3's untrusted-PDF rules changes.
- **`useSystemFonts` keeps pdf.js's default (true).** That is how Firefox and pdf.js's own viewer draw the base fonts. The standard fonts are still shipped, for Symbol, ZapfDingbats and the Linux check (UI-7).
- **Files (download approved by the user when this spec is approved):**
  - from the same release as the checked-in pdf.js: `pdfjs-6.5.438-dist.zip`, checked against the SHA-256 in `Viewer/pdfjs/VERSION`
  - only its `web/wasm/`, `web/standard_fonts/` and `web/cmaps/` folders, unchanged, into `src/Scrinium.Desktop/Viewer/pdfjs/wasm/`, `standard_fonts/` and `cmaps/`
  - `VERSION` lists the added folders, and the licence files that come in them (for example `standard_fonts/LICENSE_FOXIT`, `LICENSE_LIBERATION`) are kept
  - the existing `Viewer\**` copy rule already ships them. No NuGet packages.
  - **If the zip's hash doesn't match, or a folder is missing, stop and ask.**

**Done when:**
- **`PdfAssetRequestTests`** (pure):
  - each `kind` maps to its folder under `Viewer/pdfjs/`
  - refused: an unknown `kind`, `../` or `..\` in the name, an absolute path, a name with `/`, `\` or `:`, a wrong extension for the kind, an empty name, an id that isn't a positive integer, a message that isn't `asset:`
  - a valid request round-trips id, kind and file name.
- **`PdfPageScriptTests`:**
  - `AssetLoaded`: the id and base64 round-trip
  - `AssetFailed`: builds valid script
  - null data throws `ArgumentNullException`.
- **`PdfPageViewTests`:**
  - `ViewerUri_Always_PointsAtTheShippedViewerPage` also checks that `pdfjs/wasm/openjpeg.wasm`, `pdfjs/wasm/jbig2.wasm`, one CMap (`pdfjs/cmaps/UniJIS-UCS2-H.bcmap`) and one standard font (`pdfjs/standard_fonts/FoxitSymbol.pfb`) are in the output
  - a test reads `viewer.html` and checks that its CSP has `'wasm-unsafe-eval'` and still no `connect-src`, `http:` or `https:`.
- **Running it:**
  - *Agent:* run the UI live check (`search-and-open`, `thumbnails`) and confirm nothing regressed. The live check can't see what WebView2 draws.
  - *User, on Windows:* a viewer check is needed, but MOCK-1's splitter shows a synthetic page whatever was uploaded, so real JPX/JBIG2/CJK pages can't reach the viewer before ING-1. **Open question below.**
- `docs/ARCHITECTURE.md`: the client paragraph says how assets reach pdf.js (on demand, through the same channel), and the CSP decision gains `'wasm-unsafe-eval'` with its reason. Changing a recorded decision is why this spec asks first.
- Definition of done in AGENTS.md passes.

**Open question for the user:** how should a real JPX/JBIG2/CJK page be checked before ING-1 exists?
1. *(Recommended)* Mark VIEW-1 `(implemented, unverified)` in PLAN, and make the check part of ING-1's live verification: upload synthetic test PDFs and see them drawn.
2. Add a Debug-only switch (for example the environment variable `SCRINIUM_VIEWER_PDF=<path>`) that shows a local PDF in the viewer. You open three synthetic PDFs (made by the agent, checked in under `tests/` as fixtures, no real data) and check them by eye.

**Files:**
- `src/Scrinium.Desktop/Viewer/`:
  - `viewer.js`, `viewer.html` (CSP)
  - `PdfPageView.cs`, `PdfPageScript.cs`
  - `PdfAssetRequest.cs` (new)
  - `pdfjs/wasm/`, `pdfjs/standard_fonts/`, `pdfjs/cmaps/` (new, downloaded), `pdfjs/VERSION`
- Tests:
  - `tests/Scrinium.Desktop.Tests/Viewer/PdfAssetRequestTests.cs` (new)
  - `tests/Scrinium.Desktop.Tests/Viewer/PdfPageScriptTests.cs`, `PdfPageViewTests.cs`
- `docs/ARCHITECTURE.md`, `PLAN.md`.

**Out of scope:**
- ICC colour profiles (`qcms_bg.wasm`, needs `useWorkerFetch`). Add a PLAN follow-up only if real scans show wrong colours after ING-1.
- Changing the pdf.js version.
- Text layer, zoom, rotation and printing.
- The Linux check (UI-7).
- Server changes, ING-1, new NuGet packages.

**Notes from implementing (2026-12-18):**
- The zip's SHA-256 matched `VERSION`, and its `build/pdf.mjs` and `build/pdf.worker.mjs` are byte-identical to the checked-in files. The three folders were copied unchanged: `wasm/` 15 files (including `qcms_bg.wasm`, the `*_nowasm_fallback.js` files and `quickjs-eval.*`, which are shipped but never requested and refused by `PdfAssetRequest`), `standard_fonts/` 16, `cmaps/` 169. About 3.4 MB.
- pdf.js copies (doesn't transfer) the factory's answer between the page and its worker code, so `viewer.js` can keep its cached `Uint8Array`s.
- Agent check: the UI live check (`search-and-open`, `thumbnails`) passed against the running stack. It can't see WebView2's drawing.
- Node check (Node installed by the user, 2026-12-18; a throwaway harness in the agent's scratch folder, not in the repo): the unchanged `viewer.js` ran in Node against the checked-in pdf.js, with the app's side of `asset:` played the way `PdfPageView` does it, on synthetic PDFs. Results:
  - A JPX image asks for `wasmUrl:openjpeg.wasm` only and decodes with the right pixels.
  - Non-embedded Japanese text asks for `UniJIS-UCS2-H.bcmap` (and pdf.js also wants `Adobe-Japan1-UCS2.bcmap`) and reads 日本.
  - Symbol asks for `FoxitSymbol.pfb` and reads αβγ.
  - A page shown again asks for nothing.
  - A refused file gives a pdf.js warning, the page still loads, and the file is asked for again next time.
  - JBIG2 was not covered (no encoder at hand); it uses the same `WasmImage` / `wasmUrl` path as JPX.
  - Not covered by Node: WebView2 itself, including that it accepts `'wasm-unsafe-eval'`. That still waits for ING-1 (option 1).

**Verification (2026-12-19, the user's choice instead of waiting for ING-1):**
- Fixtures: four synthetic one-page PDFs in `tests/Scrinium.Desktop.Tests/Viewer/Fixtures/` (JPX, JBIG2 with an MMR generic region, non-embedded Japanese with `UniJIS-UCS2-H`, non-embedded Symbol), each saying what should be visible; made by `make_fixtures.py` there and kept in shape by `ViewerFixturesTests`. In Node against the checked-in pdf.js, all four decode (JPX to the exact colours, JBIG2 to the ring, text to 日本語のテキスト and αβγδ ∀∃∞∑). JBIG2 is now covered.
- Harness: a throwaway Avalonia program outside the repo (agent's scratch folder, never committed) that hosts the real `PdfPageView` with local PDFs, logs every message from the page and saves the drawn canvas as PNG (`toDataURL` posted back through `invokeCSharpAction`).
- Windows (WebView2), run by the agent: all six steps passed with no `error:` messages. Asked for exactly `openjpeg.wasm`, `jbig2.wasm`, `UniJIS-UCS2-H.bcmap` + `Adobe-Japan1-UCS2.bcmap`, `FoxitSymbol.pfb`; the first page shown again asked for nothing; a narrower window redrew it. The agent looked at the canvas PNGs: the four colours, the black ring with its dot, the Japanese text and the Greek/math glyphs were all drawn correctly. So WebView2 accepts `'wasm-unsafe-eval'` and the decoders run there.
- Linux (WebKitGTK) is UI-7, checked with the same harness and fixtures.