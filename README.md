# Scrinium

<p align="center">
  <img src="assets/logo.png" alt="Scrinium Logo" width="200">
</p>

<p align="center">
  <strong>A high-performance, distributed Document Management System (DMS) designed for scale, security, and intelligent automation.</strong>
</p>

Scrinium ingests documents, stores each file once in S3-compatible object storage (SeaweedFS by default), turns every page into a **Sheet** grouped in a **Bundle**, keeps their metadata and access rules in PostgreSQL, and makes them searchable in OpenSearch. Every search is filtered by the user's identity inside the index, so people only ever find what they are allowed to see.

**Status:** early development, working toward a proof of concept. Working end to end on the dev stack:

- **Ingestion:** uploads return `202` at once; separate processing workers then convert, split and render, extract, and OCR each file in retryable stages. PDF, JPEG, PNG and multi-page TIFF are split into pages (PDFium, out of process); Office and text formats are converted to PDF through Gotenberg first. Apache Tika reads file metadata and each page's text layer, and pages without usable text are OCR'd with Tesseract. Thumbnails are made at upload; previews are rendered on request.
- **Search:** OpenSearch full-text search over page text with filters, sorting, one hit per bundle with its matching pages, highlighted snippets, and every search filtered by the caller's user, group and role tokens. The index sits behind an alias, is kept in sync through a transactional outbox, and the Worker can be scaled out.
- **Access:** users and groups from any configured OIDC provider (Keycloak in the dev stack) become stable internal principals; provider groups map to Scrinium roles (User, Contributor, System administrator, Access administrator, Import service), and each bundle has an access list with cumulative levels Read < Write < Delete < Manage. Every outbox event records who did it, with which client, from where and when.
- **System health:** admins see whether PostgreSQL, SeaweedFS, OpenSearch, Tika, Gotenberg and Keycloak answer, the running instances, the outbox backlog and dead letters (with retry), the processing queue, stuck jobs and failures, upload and stage-time statistics, and the search cluster; they can rebuild the search index online and change its settings.
- **Desktop client:** signs in through Keycloak; searches with filters (result rows show thumbnails, facts and snippets); opens documents in docked tabs, side by side or in their own windows, with a page viewer (thumbnail strip, zoom, OCR text layer) and an inspector (document facts, file metadata, access list); a Processing screen for uploads (drag and drop, stages, failures and Retry, timeline); a status bar with index, session and problem indicators; and Settings pages for System status (with charts) and the Search index. Parts that are planned but not built yet are shown disabled, naming their PLAN item.

Next up are the rest of the proof of concept: document properties (title, type, tags), routing tags, facets, then typed fields and records. S3 storage, signed URLs and resumable uploads come after: [PLAN.md](PLAN.md).

## ⚡ Local development

Requires the .NET 10 SDK and Podman or Docker.

```powershell
.\docker\up.ps1                # Postgres, pgAdmin, OpenSearch, SeaweedFS, Gotenberg, Tika, Keycloak (waits until healthy)
dotnet test                    # unit and integration tests (no containers needed; container tests show as skipped)
.\docker\container-tests.ps1   # tests against real PostgreSQL, OpenSearch, SeaweedFS and Tika (starts its own containers)
.\docker\down.ps1              # stop (-Volumes wipes data)
```

The dev realm has two users: `user` / `password` and `admin` / `password` (an admin sees the System status and Search index pages).

To check the running system end to end, start the API, the Worker and the processing worker against the stack, then run the smoke test and the desktop UI live check:

```powershell
dotnet run --project src/Scrinium.API --launch-profile http   # in one terminal
dotnet run --project src/Scrinium.Worker                      # in another
dotnet run --project src/Scrinium.Processing                  # and a third
.\docker\e2e-smoke.ps1       # upload, index and search through the API
.\docker\ui-live-check.ps1   # drives the real desktop window headless, writes screenshots
.\docker\seed-sample-data.ps1 # loads the synthetic sample document set (docs/SAMPLE_DATA.md)
```

Service URLs, dev credentials and troubleshooting: [docker/README.md](docker/README.md).

## 🚀 Core Philosophy

- **Logical Hierarchy:** Every page is a **Sheet**. A root sheet and the sheets that point at it form a **Bundle**, which can be re-organized freely and re-assembled into a PDF on demand ("Virtual Assembly").
- **Single Source of Truth:** PostgreSQL manages all metadata and Access Control Lists (ACLs), while SeaweedFS (or any other S3-compatible store) holds the blobs.
- **Search-First Security:** Identity-aware searching is built into the core via "Security Token Injection": every indexed page carries the user, group and role tokens allowed to read it, and every search is filtered by the caller's tokens, so users only see what they are authorized to see, even in full-text search results.
- **Eventual Consistency via Outbox:** To ensure the search engine (OpenSearch) always reflects the state of the metadata (Postgres), Scrinium utilizes the **Transactional Outbox Pattern**.
- **Scale Out Every Layer:** Scrinium is built to grow with the organization using it, with every layer able to scale out on its own:
  - SeaweedFS grows by adding volume servers
  - several Workers share the outbox, with ordered index writes per sheet and bundle
  - every search document is routed by its bundle id (ids are `bundleId!sheetId`), so the index can be split into more shards without a redesign
  - separate processing workers convert, render, extract and OCR, scaled on queue depth, so the API returns as soon as a file is stored

## 🛠 Technical Stack

| Component | Technology | Purpose |
| :--- | :--- | :--- |
| **Backend** | .NET 10 | API (upload, search, renditions), Worker (outbox processor) and processing worker (ingestion pipeline) |
| **Primary Database** | PostgreSQL | Metadata, hierarchy, ACLs, and transactional outbox |
| **Object Storage** | Any S3-compatible store, through the S3 API; SeaweedFS by default | Original files and conversions, plus a page PDF, thumbnail and preview per page |
| **Rendering** | PDFium, PDFsharp, SkiaSharp, LibTiff.NET | Splitting files into pages and rendering thumbnails and previews (in a separate process) |
| **Conversion** | Gotenberg (LibreOffice) | Office and text formats to PDF |
| **Search Engine** | OpenSearch | Full-text and identity-aware search |
| **Identity** | OIDC providers (Keycloak in the dev stack) | Sign-in; users and groups become internal principals, and groups map to Scrinium roles |
| **Frontend** | Avalonia UI 12, Dock.Avalonia, LiveCharts2 | Desktop client with docked tabs and charts *(in progress)*; web client *(later, technology open)* |
| **Extraction & OCR** | Apache Tika, with Tesseract | File metadata, page text layers, and OCR of pages without usable text |
| **Automation** | Workflow engine (Elsa or our own rules, decided later) | Metadata-driven workflows *(later)* |

How the pieces fit together, a glossary, and the reasons behind each choice: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). Ingestion rules: [INGESTION.md](INGESTION.md).

## 📂 Project Structure

| Project | Purpose |
| :--- | :--- |
| `src/Scrinium.Core` | Domain models, interfaces, and pure logic (validation, roles and access decisions, access tokens, outbox payloads, health rules) |
| `src/Scrinium.Infrastructure` | EF Core/PostgreSQL repositories, S3 blob storage, OpenSearch search and index admin, Gotenberg and Tika clients, ingestion pipeline stages, outbox dispatcher, health checks |
| `src/Scrinium.API` | REST API with JWT auth: uploads (`202` + status, list, retry), search, bundles and their sheets, sheet renditions, access lists and role mappings, admin endpoints (health, outbox, processing, stats, search index) |
| `src/Scrinium.Worker` | Background service that syncs the OpenSearch index from the outbox and runs online index rebuilds |
| `src/Scrinium.Processing` | Processing worker: runs the ingestion pipeline (convert, split, extract, OCR) and on-request renditions; also the out-of-process renderer |
| `src/Scrinium.Ingestion` | Rendering and splitting (PDF, images, TIFF), Office file inspection, the out-of-process splitter |
| `src/Scrinium.DocumentGenerator` | Console app that makes the synthetic sample document set (`docker/seed-sample-data.ps1`) |
| `src/Scrinium.SearchBenchmark` | Benchmark of the search ACL filter at 10M sheets (`docker/search-benchmark.ps1`) |
| `src/Scrinium.Client` | Typed API client and view models for the clients (no Avalonia reference) |
| `src/Scrinium.Desktop` | Avalonia desktop app (`dotnet run --project src/Scrinium.Desktop`). Settings in its `appsettings.json` (section `Scrinium`: `ApiBaseUrl`, `Authority`, `HidePlanned`, `UserGuideUrl`); the command line overrides them: `--api-url <url>`, `--authority <url>`, `--user-guide-url <url>`, and `--hide-planned` hides the planned parts shown disabled, UI-28 |
| `src/Scrinium.Desktop.LiveCheck` | UI live check: drives the real desktop window against the running stack |
| `tests/*.Tests` | xUnit tests, one project per production project |
| `tests/Scrinium.Containers.Tests` | Tests against real PostgreSQL, OpenSearch, SeaweedFS and Tika (`docker/container-tests.ps1`) |

## 🗺 Roadmap

Tracked in [PLAN.md](PLAN.md) (open work, highest priority first); finished work is in [docs/HISTORY.md](docs/HISTORY.md).

## 🤖 Working with AI coding agents

Agent instructions are in [AGENTS.md](AGENTS.md) (Cline-specific rules in `.clinerules/`). To hand an agent a task, fill in [docs/TASK_TEMPLATE.md](docs/TASK_TEMPLATE.md).
