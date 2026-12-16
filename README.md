# Scrinium

<p align="center">
  <img src="assets/logo.png" alt="Scrinium Logo" width="200">
</p>

<p align="center">
  <strong>A high-performance, distributed Document Management System (DMS) designed for scale, security, and intelligent automation.</strong>
</p>

Scrinium is a sophisticated document management system...

## ⚡ Local development

Requires the .NET 10 SDK and Podman or Docker.

```powershell
.\docker\up.ps1      # Postgres, pgAdmin, Solr, SeaweedFS, Keycloak (waits until healthy)
dotnet test          # unit and integration tests (no containers needed)
.\docker\down.ps1    # stop (-Volumes wipes data)
```

Service URLs, dev credentials and troubleshooting: [docker/README.md](docker/README.md).

## 🚀 Core Philosophy

- **Logical Hierarchy:** Documents are organized into **Bundles** (logical collections) and **Sheets** (individual pages/assets), allowing for "Virtual Assembly" of complex files.
- **Single Source of Truth:** PostgreSQL manages all metadata and Access Control Lists (ACLs), while SeaweedFS provides high-performance object storage for blobs.
- **Search-First Security:** Identity-aware searching is built into the core via "Security Token Injection," ensuring users only see what they are authorized to see, even in full-text search results.
- **Eventual Consistency via Outbox:** To ensure the search engine (Solr) always reflects the state of the metadata (Postgres), Scrinium utilizes the **Transactional Outbox Pattern**.

## 🛠 Technical Stack

| Component | Technology | Purpose |
| :--- | :--- | :--- |
| **Backend** | .NET 10+ | Core API and business logic |
| **Frontend** | Avalonia UI | Cross-platform Desktop and WebAssembly client |
| **Primary Database** | PostgreSQL | Metadata, ACLs, and Transactional Outbox |
| **Object Storage** | SeaweedFS | Storage for original files, thumbnails, and previews |
| **Search Engine** | Apache Solr | High-speed full-text and identity-aware search |
| **Automation** | Elsa Workflows | Metadata-driven workflow orchestration |
| **OCR** | Tesseract | Optical Character Recognition for ingested images/PDFs |

## 🏗 Architecture Overview

### 1. Ingestion Pipeline
Documents undergo a rigorous multi-stage pipeline:
1. **Validation & Normalization:** Ensuring file integrity.
2. **Splitting:** Breaking multi-page documents into individual `Sheets`.
3. **Media Generation:** Creating a three-tier hierarchy of assets:
   - **Thumbnail:** Ultra-lightweight for grid browsing.
   - **Preview:** Optimized for document viewing.
   - **High-Res:** Original quality for printing/archiving.
4. **Intelligence:** OCR and metadata extraction.
5. **Persistence:** Atomic updates to PostgreSQL and the Outbox.

### 2. Data Consistency
To prevent "drift" between the database and the search index:
- Changes are committed to PostgreSQL and an `Outbox` table in a single transaction.
- A background worker polls the `Outbox` and pushes updates to Solr.

### 3. Security Model
Instead of filtering results *after* they are fetched from Solr, Scrinium injects identity-based security tokens into the query itself. This ensures that search performance remains high even with massive datasets and complex permission structures.

## 📂 Project Structure (Planned)

- `Scrinium.Core`: Domain models, interfaces, and business rules.
- `Scrinium.Infrastructure`: Implementations of storage, database, and search services.
- `Scrinium.API`: RESTful API and orchestration layer.
- `Scrinium.Client`: Avalonia UI application.
- `Scrinium.Worker`: Outbox processor and background tasks.
- `Scrinium.Ingestion`: Dedicated ingestion and OCR services.

## 🗺 Roadmap

- [ ] **Phase 1: Foundation** (Docker setup, Core Domain, Infrastructure scaffolding)
- [ ] **Phase 2: Ingestion Engine** (File processing, Media generation, SeaweedFS integration)
- [ ] **- Phase 3: Search & Security** (Solr integration, Outbox pattern, Security token logic)
- [ ] **Phase 4: Automation & UI** (Elsa Workflows, Avalonia UI implementation)

