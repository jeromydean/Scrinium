# Scrinium

<p align="center">
  <img src="assets/logo.png" alt="Scrinium Logo" width="200">
</p>

<p align="center">
  <strong>A high-performance, distributed Document Management System (DMS) designed for scale, security, and intelligent automation.</strong>
</p>

Scrinium ingests documents, stores each file once in S3-compatible object storage (SeaweedFS by default), turns every page into a **Sheet** grouped in a **Bundle**, keeps their metadata and access rules in PostgreSQL, and makes them searchable in OpenSearch. Every search is filtered by the user's identity inside the index, so people only ever find what they are allowed to see.

![Search results in the desktop client: matching pages, highlighted words, and each document's status, tags and due date](docs/images/search.png)

**Status:** in active development, and not ready for real documents yet: the audit log, encryption at rest, and deletion and retention are still to be built. Working end to end on the dev stack:

- **Ingestion:** uploads return `202` at once; separate processing workers then convert, split and render, extract, and OCR each file in retryable stages. PDF, JPEG, PNG and multi-page TIFF are split into pages (PDFium, out of process); Office and text formats are converted to PDF through Gotenberg first. Apache Tika reads file metadata and each page's text layer, and pages without usable text are OCR'd with Tesseract, several pages at a time. When a scan is crooked, sideways or faint and reads poorly, OCR tries again on a straightened, cleaned-up copy and keeps the better result; the stored page never changes, and the selectable text and search marks still line up with it. 1D and 2D barcodes are read on every page. Thumbnails are made at upload; previews are rendered on request.
- **Search:** OpenSearch full-text search over titles and page text, with one hit per bundle, its matching pages and highlighted snippets. A barcode's value, or the beginning of it, finds its page. Quick filters above the results and a full filter panel show live counts (file type, document type, status, assignee, tags, author, uploader, and dates, with a histogram of upload dates); clicking a value such as a type or an author filters by it. Results sort by nine fields, and "Similar" finds documents like the selected one. Every search is filtered by the caller's user, group and role tokens. The index sits behind an alias, is kept in sync through a transactional outbox, and the Worker can be scaled out.
- **Document properties:** a title, a document type from a managed list, and tags, set at upload, in the inspector, or (type and tags) on many documents at once. When two people edit the same document, the second is told instead of overwriting the first.
- **Status, assignee and dates:** each document type picks its statuses from a shared list, and a document can be assigned to a person or group and have a document, due and expiry date. Set them on one document or many at once, and filter for what is assigned to you, overdue or expired.
- **Access:** users and groups from any configured OIDC provider (Keycloak in the dev stack) become stable internal principals; provider groups map to Scrinium roles (User, Contributor, System administrator, Access administrator, Records manager, Import service), and each bundle has an access list with cumulative levels Read < Write < Delete < Manage. Every outbox event records who did it, with which client, from where and when.
- **Routing with Access tags:** an Access tag gives chosen groups Read or Write while it is on a document, so one department hands a document to the next by tagging it. Rules on each tag say who may add and remove it, and people see what a tag changes before they apply it.
- **System health:** admins see whether PostgreSQL, blob storage, OpenSearch, Tika, Gotenberg and Keycloak answer, the running instances, the outbox backlog and dead letters (with retry), the processing queue, stuck jobs and failures, upload and stage-time statistics, search counts and response times, and the search cluster; they can rebuild the search index online and change its settings.
- **Desktop client:** signs in through Keycloak.
  - *Home:* document counts, a chart of documents added per week, the newest documents and your latest uploads; each opens what it shows.
  - *Search:* results as a list, table or grid with a preview, and bulk changes to tags, type, status, assignee and dates. Most of it works from the keyboard, with single-key tagging, typing and status.
  - *Documents:* open in docked tabs, side by side or in their own windows, with a page viewer (thumbnail strip, zoom, rotate, find, OCR text layer) and an inspector (properties, file metadata, page text and barcodes, access list). Panels open when needed and can be pinned.
  - *Processing:* uploads by drag and drop, with stages, failures and Retry, and a timeline.
  - *Settings and account:* tags, document types, statuses, Access tags, System status (with charts) and the search index; personal preferences (theme, default sort, zoom); and "My account" with the user's groups, roles and permissions.
  - Parts that are planned but not built yet are shown disabled, naming their PLAN item.

## 📸 Screenshots

The desktop client with the synthetic sample documents (`docker/seed-sample-data.ps1`); no real data.

**A document in the viewer,** with the searched word marked and its details beside it:

![A contract open in the viewer, dark theme: page thumbnails, the page with a highlighted word, and the details with status, assignee, tags and dates](docs/images/viewer.png)

**Home,** with documents added per week by type:

![Home: document counts, a stacked chart of documents added per week, the newest documents and the latest uploads](docs/images/home.png)

**Access tags,** showing which group gets access through which tag:

![The Access tags routing map: groups as rows, Access tags as columns, and what each group may do](docs/images/access-tags.png)

## 🔭 What's next

Planned, not built yet. The order can change; [PLAN.md](PLAN.md) has the full list.

- **AI assistants (MCP):** connect an assistant through the [Model Context Protocol](https://modelcontextprotocol.io) and ask "find the Acme contract and tell me the notice period" or "what is assigned to me and due this week?". The first version is read-only and off by default, and an assistant sees only what the signed-in person may see. Uploads and small changes such as tags or status come later; deleting documents and changing access stay out of reach. Scrinium will work fully without it. Draft design: [MCP-1](docs/tasks/MCP-1.md).
- **Suggestions with review:** titles, types, tags and dates proposed by rules, page text or an assistant, applied only when a person accepts them.
- **Typed fields and records:** your own fields per document type, and records such as a customer, property or employee that documents link to.
- **Versions and page editing:** numbered document versions, moving and merging pages, and downloads as PDF or as the original file.
- **Saved searches:** kept per user, and shown on Home.
- **Import and automation:** watched folders, scanner drop folders and an email inbox, and workflow rules triggered by metadata changes.
- **Web client:** Scrinium in the browser; the technology is still open.
- **Before real documents:** the audit log, encryption at rest, retention and legal hold, and resumable uploads.

## ⚡ Local development

Requires the .NET 10 SDK and Podman or Docker.

```powershell
.\docker\up.ps1                # Postgres, pgAdmin, OpenSearch, SeaweedFS, Gotenberg, Tika, Keycloak (waits until healthy)
dotnet test                    # unit and integration tests (no containers needed; container tests show as skipped)
.\docker\container-tests.ps1   # tests against real PostgreSQL, OpenSearch, SeaweedFS and Tika (starts its own containers)
.\docker\down.ps1              # stop (-Volumes wipes data)
```

The main dev users are `user` / `password` and `admin` / `password` (`admin` also sees the Settings pages). Eight more, for trying out Access tags, are listed in [docker/README.md](docker/README.md).

To check the running system end to end, start the API, the Worker and the processing worker against the stack, then run the smoke test and the desktop UI live check:

```powershell
dotnet run --project src/Scrinium.API --launch-profile http   # in one terminal
dotnet run --project src/Scrinium.Worker                      # in another
dotnet run --project src/Scrinium.Processing                  # and a third
.\docker\e2e-smoke.ps1       # upload, index and search through the API
.\docker\ui-live-check.ps1   # drives the real desktop window headless, writes screenshots
.\docker\seed-sample-data.ps1 # loads synthetic sample documents with types, tags, barcodes and spread-out dates (docs/SAMPLE_DATA.md)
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
| **Rendering** | PDFium, PDFsharp, SkiaSharp, LibTiff.NET | Splitting files into pages, rendering thumbnails and previews, and straightening scans for OCR (in a separate process) |
| **Conversion** | Gotenberg (LibreOffice) | Office and text formats to PDF |
| **Barcodes** | ZXingCpp | Reading 1D and 2D barcodes on every page (in a separate process) |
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
| `src/Scrinium.API` | REST API with JWT auth: uploads (`202` + status, list, retry), search, facets and similar documents, bundles with their sheets and properties, tags and document types, sheet renditions, access lists, Access tags and role mappings, admin endpoints (health, outbox, processing, stats, search index) |
| `src/Scrinium.Worker` | Background service that syncs the OpenSearch index from the outbox and runs online index rebuilds |
| `src/Scrinium.Processing` | Processing worker: runs the ingestion pipeline (convert, split, extract, read barcodes, OCR) and on-request renditions; also the out-of-process renderer |
| `src/Scrinium.Ingestion` | Rendering and splitting (PDF, images, TIFF), barcode reading, Office file inspection, the out-of-process splitter |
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
