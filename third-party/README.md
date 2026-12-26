# Third-party software

Scrinium itself is MIT licensed ([LICENSE](../LICENSE)). This folder records the
third-party software it uses and holds the license and notice texts those
licenses require us to pass on.

- `licenses/` has one file per component (or per family of packages with the
  same license and copyright holder).
- The whole folder is copied into the build and publish output of the programs we
  distribute (`Scrinium.API`, `Scrinium.Worker`, `Scrinium.Processing`, `Scrinium.Desktop`) as
  `third-party/`, so the notices travel with the binaries. Nearly every license
  below (MIT, BSD, Apache-2.0, PostgreSQL) requires this when binaries are given
  to anyone else.

Audited 2026-12-18 from the resolved package graph (`dotnet list package
--include-transitive`), the .nuspec metadata in the local NuGet cache, the actual
build output folders, the vendored pdf.js release and `docker-compose.yml`.

## Shipped with Scrinium.Desktop

| Component | Version | License | File |
|---|---|---|---|
| Avalonia (`Avalonia.*`) | 12.2.2 | MIT | `avalonia.txt` |
| Avalonia.Controls.WebView | 12.1.2 | MIT | `avalonia.txt` |
| Avalonia.Controls.DataGrid (UI-42) | 12.1.2 | MIT | `avalonia.txt` |
| ANGLE (`Avalonia.Angle.Windows.Natives`, native `libEGL`/`libGLESv2`) | 2.1.27548.20260419 | BSD-3-Clause | `angle.txt` |
| SkiaSharp, SkiaSharp.HarfBuzz, HarfBuzzSharp (managed + native assets) | 3.119.4, 3.119.4, 8.3.1.3 and 8.3.1.5 | MIT | `skiasharp-harfbuzzsharp.txt` |
| Native libraries inside SkiaSharp/HarfBuzzSharp (Skia, HarfBuzz, FreeType, libpng, zlib, Expat, libjpeg-turbo, libwebp, ...) | bundled | BSD-3-Clause, MIT, FTL, zlib, IJG, ... | `skiasharp-harfbuzzsharp-third-party-notices.txt` |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | `communitytoolkit-mvvm.md`, `communitytoolkit-mvvm-third-party-notices.txt` |
| MicroCom.Runtime | 0.11.7 | MIT | `microcom-runtime.txt` |
| Tmds.DBus.Protocol | 0.94.1 | MIT | `tmds-dbus-protocol.txt` |
| Microsoft.Extensions.* (including Microsoft.Extensions.Configuration.Json and its Configuration, FileExtensions and FileProviders dependencies, for `appsettings.json`; HELP-1) | 10.0.x | MIT | `dotnet.txt`, `dotnet-runtime-10.0-third-party-notices.txt` |
| Material.Icons.Avalonia, Material.Icons (UI-12) | 3.0.2 | MIT | `material-icons.txt` |
| Dock (`Dock.Avalonia`, `Dock.Avalonia.Themes.Fluent`, `Dock.Model.Mvvm` and their `Dock.*` dependencies; DOCK-1) | 12.2.0 | MIT | `dock.txt` |
| LiveCharts2 (`LiveChartsCore.SkiaSharpView.Avalonia`, `LiveChartsCore.SkiaSharpView`, `LiveChartsCore`; CHART-1) | 2.2.0 | MIT | `livecharts.txt` |
| Material Design Icons by Pictogrammers (path data inside `Material.Icons.dll`) | from Material.Icons 3.0.2 | Apache-2.0 (Pictogrammers Free License) | `material-design-icons.txt` |
| pdf.js (`pdf.mjs`, `pdf.worker.mjs`) | 6.5.438 | Apache-2.0 | `pdfjs.txt` |
| Adobe CMaps (`pdfjs/cmaps`) | from pdf.js 6.5.438 | BSD-3-Clause | `pdfjs-cmaps-adobe.txt` |
| Foxit standard fonts (`pdfjs/standard_fonts/Foxit*.pfb`) | from pdf.js 6.5.438 | BSD-3-Clause (PDFium) | `pdfjs-fonts-foxit.txt` |
| JBIG2 decoder (`pdfjs/wasm/jbig2*`) | from pdf.js 6.5.438 | BSD-3-Clause (PDFium) + Apache-2.0 (Mozilla wrapper) | `pdfjs-jbig2.txt`, `pdfjs-jbig2-wrapper.txt` |
| OpenJPEG (`pdfjs/wasm/openjpeg*`) | from pdf.js 6.5.438 | BSD-2-Clause | `pdfjs-openjpeg.txt`, `pdfjs-openjpeg-wrapper.txt` |
| qcms (`pdfjs/wasm/qcms_bg.wasm`) | from pdf.js 6.5.438 | MIT | `pdfjs-qcms.txt`, `pdfjs-qcms-wrapper.txt` |
| QuickJS (`pdfjs/wasm/quickjs-eval*`) | from pdf.js 6.5.438 | MIT | `pdfjs-quickjs.txt`, `pdfjs-quickjs-wrapper.txt` |

The pdf.js files are unmodified (see `src/Scrinium.Desktop/Viewer/pdfjs/VERSION`);
their original license files also stay next to them in that folder. pdf.js has no
Apache `NOTICE` file, so Apache-2.0 §4(d) adds nothing.

## Shipped with Scrinium.API

| Component | Version | License | File |
|---|---|---|---|
| ASP.NET Core packages (`Microsoft.AspNetCore.*`) | 10.0.x | MIT | `dotnet.txt`, `aspnetcore-third-party-notices.txt` |
| Entity Framework Core (`Microsoft.EntityFrameworkCore.*`) | 10.0.x | MIT | `microsoft-identitymodel-openapi-efcore.txt` |
| Npgsql, Npgsql.EntityFrameworkCore.PostgreSQL | 10.0.4 | PostgreSQL | `npgsql.txt` |
| Swashbuckle.AspNetCore | 10.3.1 | MIT | `swashbuckle.txt` |
| Microsoft.IdentityModel.*, System.IdentityModel.Tokens.Jwt, Microsoft.OpenApi | various | MIT | `microsoft-identitymodel-openapi-efcore.txt` |
| Microsoft.Bcl.Cryptography, Microsoft.Extensions.* | 10.0.x | MIT | `dotnet.txt`, `dotnet-runtime-10.0-third-party-notices.txt` |
| EF Core design-time tooling copied to the output by `Microsoft.EntityFrameworkCore.Design`: Roslyn (`Microsoft.CodeAnalysis.*`), `Microsoft.Build.Framework`, `Microsoft.VisualStudio.SolutionPersistence`, `System.CodeDom`, `System.Composition.*` | various | MIT | `dotnet.txt`, `roslyn-third-party-notices.rtf`, `msbuild-third-party-notices.txt`, `solution-persistence-notice.txt`, `dotnet-runtime-6.0-third-party-notices.txt`, `dotnet-runtime-9.0-third-party-notices.txt` |
| Mono.TextTemplating (same) | 3.0.0 | MIT | `mono-texttemplating.txt` |
| Newtonsoft.Json (same) | 13.0.x | MIT | `newtonsoft-json.md` |
| Humanizer.Core (same) | 2.14.1 | MIT | `humanizer.txt` |
| Microsoft.Extensions.Http.Resilience and its Microsoft.Extensions.* dependencies (ARCH-3c), System.Threading.RateLimiting | 10.11.1, 8.0.0 | MIT | `dotnet.txt` |
| Polly.Core, Polly.Extensions, Polly.RateLimiting (via Microsoft.Extensions.Http.Resilience) | 8.4.2 | BSD-3-Clause | `polly.txt` |
| AWS SDK for .NET (`AWSSDK.S3`, `AWSSDK.Core`; STOR-1) | 4.0.104.12, 4.0.103 | Apache-2.0 | `aws-sdk-net.txt` |

## Shipped with Scrinium.Worker

Microsoft.Extensions.* (including Microsoft.Extensions.Http.Resilience 10.11.1)
and System.Diagnostics.EventLog (MIT, `dotnet.txt`,
`dotnet-runtime-10.0-third-party-notices.txt`), Entity Framework Core (MIT),
Npgsql (PostgreSQL, `npgsql.txt`), Polly 8.4.2 (BSD-3-Clause, `polly.txt`) and,
through `Scrinium.Infrastructure` though it uses no blob storage, the AWS SDK for
.NET (Apache-2.0, `aws-sdk-net.txt`).

## Shipped with Scrinium.Processing

The same as Scrinium.Worker (ARCH-3): Microsoft.Extensions.*, Entity Framework
Core, Npgsql and Polly. Plus the renderer (ING-1), through `Scrinium.Ingestion`:

| Component | Version | License | File |
|---|---|---|---|
| AWS SDK for .NET (`AWSSDK.S3`, `AWSSDK.Core`; STOR-1) | 4.0.104.12, 4.0.103 | Apache-2.0 | `aws-sdk-net.txt` |
| PDFtoImage | 5.2.1 | MIT | `pdftoimage.txt` |
| PDFium (native, `bblanchon.PDFium.Win32`/`.Linux`/`.macOS` and the other platform packages PDFtoImage pulls in) | 147.0.7690 | BSD-3-Clause and Apache-2.0 | `pdfium.txt` |
| PDFsharp | 6.2.4 | MIT | `pdfsharp.txt` |
| BitMiracle.LibTiff.NET | 2.4.660 | BSD-3-Clause, plus libtiff's notice | `libtiff-net.txt` |
| ZXingCpp with the native zxing-cpp 3.2.0 (ING-8) | 0.5.4 | Apache-2.0 | `zxing-cpp.txt` |
| libzint (inside the native zxing-cpp) | 2.16.0 | BSD-3-Clause; small parts MIT, Apache-2.0, GFDL-1.2 and a BSI notice | `zint.txt` |
| libzueci, with a UTF-8 decoder (inside the native zxing-cpp) | bundled | BSD-3-Clause, MIT | `libzueci.txt` |
| SkiaSharp and its native assets (including `SkiaSharp.NativeAssets.Linux.NoDependencies`) | 3.119.4 | MIT, bundled libraries as for Scrinium.Desktop | `skiasharp-harfbuzzsharp.txt`, `skiasharp-harfbuzzsharp-third-party-notices.txt` |
| System.Security.Cryptography.Pkcs (pinned for PDFsharp, NU1902/NU1903) | 10.0.16 | MIT | `dotnet.txt` |
| Tesseract's glyphless font (`tessdata/pdf.ttf`, embedded in `Scrinium.Ingestion` and in the page PDFs of OCR'd pages, VIEW-2) | from Tesseract 5.5.0 | Apache-2.0 | `tesseract-glyphless-font.txt` |

None of the packages ships a license file, so the texts were written from the
license each `.nuspec` declares, with its copyright line. The libraries PDFium
bundles (FreeType, libjpeg-turbo, OpenJPEG, Little CMS, libpng, zlib) still need
their full notices from the pdfium-binaries release (LIC-4 in PLAN.md). The texts of ZXingCpp and
what it bundles were copied from their sources (LIC-5).

`Scrinium.DocumentGenerator` and `Scrinium.Desktop.LiveCheck` (dev tools, not
distributed) reference `Scrinium.Ingestion` for `SyntheticPdf` and the D19
benchmark, so they carry the same packages.

## Used but not distributed

These have no notice obligations as long as we don't hand them to anyone. If that
changes, add their files here.

| Component | License | Where |
|---|---|---|
| xunit.v3, xunit.runner.visualstudio, xunit.analyzers | Apache-2.0 | test projects |
| Moq | BSD-3-Clause | test projects |
| Castle.Core (via Moq) | Apache-2.0 | test projects |
| SQLitePCLRaw.* (SQLite itself is public domain) | Apache-2.0 | `Scrinium.API.Tests`, `Scrinium.Ingestion.Tests` |
| Microsoft.NET.Test.Sdk, coverlet.collector, Microsoft.AspNetCore.Mvc.Testing, Microsoft.EntityFrameworkCore.Sqlite, Microsoft.Extensions.TimeProvider.Testing, Avalonia.Headless.XUnit | MIT | test projects |
| Avalonia.Headless | MIT | `Scrinium.Desktop.LiveCheck` (dev tool) |
| Testcontainers, Testcontainers.PostgreSql 4.17.0, with Docker.DotNet.Enhanced.* 4.3.3, BouncyCastle.Cryptography 2.7.0, SharpZipLib 1.4.2, SSH.NET 2026.0.0 (TEST-2; texts in `testcontainers.txt`) | MIT | `Scrinium.Containers.Tests` |
| Bogus 35.6.5 (TEST-5, sample data; text in `bogus.txt`) | MIT | `Scrinium.DocumentGenerator` (dev tool), `Scrinium.DocumentGenerator.Tests` |
| dotnet-ef | MIT | local tool (`dotnet-tools.json`) |
| PostgreSQL (`postgres:19-alpine`) | PostgreSQL | dev stack, pulled from Docker Hub |
| pgAdmin (`dpage/pgadmin4`) | PostgreSQL | dev stack |
| OpenSearch (`opensearchproject/opensearch:3.10.1`, SEARCH-14; used unmodified) | Apache-2.0 | dev stack, container tests |
| SeaweedFS (`chrislusf/seaweedfs`) | Apache-2.0 | dev stack |
| Gotenberg (`gotenberg/gotenberg:8.40.0`, CONV-1; used unmodified; text in `gotenberg.txt`) | MIT | dev stack, container tests |
| LibreOffice, inside the Gotenberg image (version 26.8.2.2; notice in `libreoffice.txt`) | MPL-2.0, some Apache-2.0 | dev stack, container tests |
| Apache Tika (`apache/tika:4.3.0-full`, ING-5, OPS-6; used unmodified; NOTICE and license in `apache-tika.txt`; the server jar bundles libraries under their own licenses, listed in its LICENSE, copied there) | Apache-2.0 | dev stack, container tests |
| Tesseract OCR 5.5.0 (leptonica 1.86.0) with the `deu eng fra ita jpn osd spa` language packs, inside the Tika image (used unmodified; called through Tika's `ocr` preset for OCR, ING-3, which reads `eng+deu` and `osd`; the Debian copyright files of the engine, leptonica and those packs in `tesseract-ocr.txt`) | Apache-2.0 (Tesseract, language data), BSD-2-Clause (leptonica) | dev stack, container tests |
| Keycloak (`quay.io/keycloak/keycloak`) | Apache-2.0 | dev stack |
| .NET runtime and ASP.NET Core shared framework | MIT | installed on the target machine; the apps are framework-dependent. A self-contained publish ships the runtime: then its notices (`dotnet-runtime-10.0-third-party-notices.txt`, `aspnetcore-third-party-notices.txt`) are already here |

The dev stack's container images are referenced, never rebuilt or redistributed
by us. Images such as `postgres:*-alpine` contain GPL components (BusyBox, musl
tools); that only matters if we ever ship images ourselves.

## Not third-party

`assets/logo.png` is the Scrinium author's own work.

## Findings

- No package in the NuGet graph has a GPL, LGPL, AGPL or other copyleft license, and none has a
  non-commercial or "source available" license.
- The shipped programs contain no copyleft components, with one tiny exception:
  libzint, inside ZXingCpp's native library, has one circle-drawing function of about
  20 lines from Rosetta Code (GNU FDL 1.2). It draws MaxiCode symbols, which Scrinium
  never does. pdf.js's release also
  includes Liberation Sans 1.07.4 (GPL-2.0 with a font exception); we removed
  it (LIC-1) because pdf.js never loads it with our settings (`useSystemFonts`
  on, so only Symbol/ZapfDingbats are fetched; XFA forms off). Don't add it back
  when updating pdf.js (`PdfPageViewTests` checks this).
- None of the licenses restricts how Scrinium itself is licensed. Apache-2.0
  (pdf.js) is compatible with MIT for a combined distribution.
- `Microsoft.EntityFrameworkCore.Design` copies about 20 design-time assemblies
  (Roslyn, MSBuild, Newtonsoft.Json, ...) into the API output. They are MIT, so
  this is not a license problem, only weight.
- `Avalonia.BuildServices` (pulled in by Avalonia) sends anonymous build
  telemetry from developer machines. That is not a license matter. Set
  `AVALONIA_TELEMETRY_OPTOUT=1` to turn it off.

## Open items

Tracked as `LIC-*` items in [PLAN.md](../PLAN.md).

1. **Keeping this current:** package versions float (`10.*`), so this list drifts.
   Re-run the audit whenever packages change, at least before each release, and
   add a license check to CI (OPS-1).

## Updating

When you add or upgrade a package, or vendor a file:

1. `dotnet list package --include-transitive` and look up the new package's
   `<license>` in its `.nuspec` (`%USERPROFILE%\.nuget\packages\<id>\<version>\`).
2. Check the license is permissive (MIT, BSD, Apache-2.0, PostgreSQL, zlib,
   OFL-1.1, ...). Anything else (GPL, LGPL, AGPL, SSPL, "non-commercial",
   commercial) needs the user's decision first.
3. Check whether it reaches a shipped output folder (`src/<App>/bin/...`). If it
   does, copy its license and notice files from the `.nupkg` into `licenses/`
   (if it only declares an SPDX expression, write the standard text with the
   copyright line from the `.nuspec`), and add a row above.