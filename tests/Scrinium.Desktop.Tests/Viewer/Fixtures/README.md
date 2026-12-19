# Viewer fixtures

Synthetic one-page PDFs that make pdf.js ask for its optional assets (VIEW-1). Use them to check the page viewer by eye, on Windows (WebView2) and Linux (WebKitGTK, UI-7). Each page says what should be visible.

| File | Exercises | pdf.js asks for |
|---|---|---|
| `1-jpx-image.pdf` | JPEG 2000 image (lossless JP2): a square in four colours | `wasm/openjpeg.wasm` |
| `2-jbig2-image.pdf` | JBIG2 image (embedded, MMR generic region): a black ring with a dot | `wasm/jbig2.wasm` |
| `3-cjk-text.pdf` | Japanese text, Type0 font not embedded, `UniJIS-UCS2-H` | `cmaps/UniJIS-UCS2-H.bcmap`, `cmaps/Adobe-Japan1-UCS2.bcmap` |
| `4-symbol-font.pdf` | Standard Symbol font, not embedded: Greek letters and math symbols | `standard_fonts/FoxitSymbol.pfb` |

The CJK page needs a Japanese system font on the machine (Windows has one; on Linux install for example Noto Sans CJK), because pdf.js draws non-embedded CJK fonts with system fonts.

`ViewerFixturesTests` keeps them shaped as described. To make them again: `python make_fixtures.py <output-dir>` (needs Pillow with JPEG 2000 support). All content is synthetic.
