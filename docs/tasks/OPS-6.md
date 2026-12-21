# OPS-6: Move Tika to the newest 4.x image

**PLAN item:** OPS-6 **Status:** done (2026-12-21)

**Decisions already made (don't revisit):**
- The user decided on 2026-12-21 to move from `apache/tika:3.4.0.0-full` to the newest stable **4.x `-full`** tag, before ING-3. It must be the `-full` variant, because ING-3 needs Tesseract.
- Tika stays a separate container that only the processing worker calls (ARCHITECTURE.md decision rows "Apache Tika for metadata and text extraction" and "OCR: Tesseract through Tika").
- The client behavior that ING-5 measured stays the same: one attempt per request (`HttpResilience.DisableRetry`), a 422 means "can't parse", page text comes from `Accept: text/xml`, no OCR and no embedded files on every request, and only the `meta`, `tika` and `version` routes are open.

**Goal:** The dev stack and the container tests run the newest stable 4.x `-full` Tika image with the same settings, and the extraction results ING-5 depends on are measured again on it.

**Done when:**
- The tag is the newest stable 4.x `-full` when the image is pulled (`4.3.0-full` was the newest on 2026-12-21; use a newer stable 4.x if one exists, no milestone/RC/beta tags). Write the exact tag in `docker-compose.yml` and `ContainerImages.Tika`. `ContainerImagesTests.Tags_MatchDockerCompose` passes.
- The server config gives the same settings on 4.x: 60 s task timeout, forked child JVM with `-Xmx1g`, only the `meta`, `tika` and `version` endpoints. If 4.x no longer reads `docker/tika/tika-config.xml`, write the config in the format 4.x reads instead. A new config file needs your approval first, because replacing the old one means deleting it (AGENTS.md "Ask first"). Update the `command`/volume in `docker-compose.yml` and the mount in `TikaFixture` to match.
- The ING-5 spike's checks run again on the 4.x image, with the same files and curl requests, and the results are written to a new section of `docs/benchmarks/ING-5.md` ("Re-run on 4.x"), set against the 3.x numbers:
  - `/meta` keys for PDF (with an Info dictionary), DOCX core properties and JPEG/TIFF with GPS: same key names, or what changed;
  - `/tika` with `Accept: text/xml`: page divs per page, where the `embedded` marker sits, the XML declaration and `&#0;`;
  - the 422 cases (password PDF, PNG and DOCX declared as PDF, empty body), the truncated PDF (200 with recovered pages), and random bytes as `application/octet-stream`;
  - `X-Tika-OCRskipOcr: true` and `X-Tika-Skip-Embedded: true` still work (a PDF with an attached PDF gives only its own pages; a scanned-image page gives no text and no OCR delay). If 4.x renamed either header, change the constant in `TikaExtractor` and its unit test;
  - a route outside the allowed list answers 404, and a parse past the task timeout still drops the connection and restarts the child;
  - which Tesseract version and language packs the 4.x image carries (for ING-3).
- If a measured result differs from 3.x, change `TikaExtractor`, `TikaPageTextReader` or `TikaMetadataMapper` (and `FileMetadataPolicy` for a new location key) so the behavior ING-5 specified stays the same, with a unit test for each change. Don't change a container test's assertion to fit 4.x; if one looks wrong for 4.x, stop and ask.
- `.\docker\container-tests.ps1 -Filter TikaExtractionTests` passes, and so does the full container test run.
- Dev stack reset (`.\docker\down.ps1 -Volumes`, `.\docker\up.ps1`), then `.\docker\e2e-smoke.ps1` and the UI live checks `page-text-search` and `result-row` pass against the 4.x image.
- The tag is updated everywhere it is written: `docs/ARCHITECTURE.md`, `docker/README.md`, `third-party/README.md` (Tika and the Tesseract version), `third-party/licenses/apache-tika.txt` (NOTICE and license from the 4.x image). `docs/tasks/ING-5.md` and the 3.x part of the benchmark stay as they are (history).
- Definition of done in AGENTS.md passes, including container tests (item 5).

**Files:** `docker-compose.yml`, `docker/tika/` (config), `tests/Scrinium.Containers.Tests/ContainerImages.cs`, `tests/Scrinium.Containers.Tests/TikaFixture.cs`, `docs/benchmarks/ING-5.md`, the docs and `third-party/` files above. Code under `src/Scrinium.Infrastructure/Extraction/Tika/` and `src/Scrinium.Core/Ingestion/` only if a measurement shows a difference.

**Out of scope:** OCR (ING-3: no OCR request, no `text_source`); OPS-5 (no egress); new endpoints such as `/rmeta`; new metadata keys beyond keeping today's mapping; the Gotenberg image.

**Notes:** Pulling the new image needs network access (`podman pull`, or `up.ps1` pulls it). Tika 4.x may need a different config format and may have changed defaults; check the 4.x release notes for server config, header names and `/tika` output before measuring.