# Scrinium

<p align="center">
  <img src="assets/logo.png" alt="Scrinium Logo" width="200">
</p>

<p align="center">
  <strong>A high-performance, distributed Document Management System (DMS) designed for scale, security, and intelligent automation.</strong>
</p>

Scrinium ingests documents, stores each file once in SeaweedFS, turns every page into a **Sheet** grouped in a **Bundle**, keeps their metadata and access rules in PostgreSQL, and makes them searchable in Solr. Every search is filtered by the user's identity inside the index, so people only ever find what they are allowed to see.

**Status:** early development. The API, Worker, ingestion and identity-aware search are implemented and unit/integration tested; the desktop client is started (a window that checks the API), and OCR and a real PDF splitter are not built yet. Current work: [PLAN.md](PLAN.md).

## ⚡ Local development

Requires the .NET 10 SDK and Podman or Docker.

```powershell
.\docker\up.ps1      # Postgres, pgAdmin, Solr, SeaweedFS, Keycloak (waits until healthy)
dotnet test          # unit and integration tests (no containers needed)
.\docker\down.ps1    # stop (-Volumes wipes data)
```

Service URLs, dev credentials and troubleshooting: [docker/README.md](docker/README.md).

## 🚀 Core Philosophy

- **Logical Hierarchy:** Every page is a **Sheet**. A root sheet and the sheets that point at it form a **Bundle**, which can be re-organized freely and re-assembled into a PDF on demand ("Virtual Assembly").
- **Single Source of Truth:** PostgreSQL manages all metadata and Access Control Lists (ACLs), while SeaweedFS provides high-performance object storage for blobs.
- **Search-First Security:** Identity-aware searching is built into the core via "Security Token Injection," ensuring users only see what they are authorized to see, even in full-text search results.
- **Eventual Consistency via Outbox:** To ensure the search engine (Solr) always reflects the state of the metadata (Postgres), Scrinium utilizes the **Transactional Outbox Pattern**.

## 🛠 Technical Stack

| Component | Technology | Purpose |
| :--- | :--- | :--- |
| **Backend** | .NET 10 | API (ingestion, orchestration) and Worker (outbox processor) |
| **Primary Database** | PostgreSQL | Metadata, hierarchy, ACLs, and transactional outbox |
| **Object Storage** | SeaweedFS (S3 API planned, so any S3-compatible store works) | Original files, plus a preview and thumbnail per page |
| **Search Engine** | Apache Solr | Full-text and identity-aware search |
| **Identity** | Keycloak | OIDC sign-in; roles and groups become access tokens |
| **Frontend** | Avalonia UI 12 | Desktop client *(in progress)*; web client *(later, technology open)* |
| **OCR** | Tesseract (through Apache Tika) | Text extraction from pages *(planned)* |
| **Automation** | Workflow engine (Elsa or our own rules, decided later) | Metadata-driven workflows *(later)* |

How the pieces fit together, a glossary, and the reasons behind each choice: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). Ingestion rules: [INGESTION.md](INGESTION.md).

## 📂 Project Structure

| Project | Purpose |
| :--- | :--- |
| `src/Scrinium.Core` | Domain models, interfaces, and pure logic (validation, access tokens, outbox payloads) |
| `src/Scrinium.Infrastructure` | EF Core/PostgreSQL repositories, SeaweedFS storage, Solr search, ingestion service, outbox dispatcher |
| `src/Scrinium.API` | REST API (document upload) |
| `src/Scrinium.Worker` | Background service that syncs Solr from the outbox |
| `src/Scrinium.Ingestion` | Document splitting (currently a mock; real PDF splitting and OCR planned) |
| `src/Scrinium.DocumentGenerator` | Console app for stress-testing ingestion |
| `tests/*.Tests` | xUnit tests, one project per production project |
| `src/Scrinium.Client` | Typed API client and view models for the clients (no Avalonia reference) |
| `src/Scrinium.Desktop` | Avalonia desktop app (`dotnet run --project src/Scrinium.Desktop`, optional `--api-url <url>`) |

## 🗺 Roadmap

Tracked in [PLAN.md](PLAN.md) (open work, highest priority first); finished work is in [docs/HISTORY.md](docs/HISTORY.md).

## 🤖 Working with AI coding agents

Agent instructions are in [AGENTS.md](AGENTS.md) (Cline-specific rules in `.clinerules/`). To hand an agent a task, fill in [docs/TASK_TEMPLATE.md](docs/TASK_TEMPLATE.md).
