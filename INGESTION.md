# Scrinium Ingestion Rules

This document defines the mandatory workflow for any file entering the **Scrinium** system via the API.

## 1. Entry Point
- **Mode:** API-driven (Option C).
- **Payload:** A file upload request via REST.

## 2. Validation & Normalization
- **MIME Type Validation:** Only `application/pdf`, `image/jpeg`, `image/png`, and `image/tiff` are accepted.
- **Size Constraint:** Files must not exceed the configured maximum size (default: 50MB).
- **Normalization:** All valid incoming files must be converted to a standardized PDF format before further processing.

## 3. Splitting & Media Generation
Upon receiving a multi-page document, the system performs "Virtual Splitting":
- **Page Boundary Detection:** The normalized PDF is split into individual pages.
- **Media Generation:** For every individual page, the following assets are generated and stored in **SeaweedFS**:
    - **Thumbnail:** Small, highly compressed image for grid/list views.
    - **Preview:** Medium-resolution image for quick side-panel viewing.
    - **High-Res:** The full-quality version used for viewing and bundle assembly.
- **Provenance Tracking:** Every page must carry an `OriginalBundleID` to track its physical origin, regardless of how it is later re-organized.

## 4. Hierarchy & Organization

> **Status:** this section is the target design. The code does not match it yet: it still has separate `Bundle` and `Sheet` tables, no promotion/demotion, and calls `SheetOrder` `SequenceNumber`. The refactor is tracked in PLAN.md ("Single document table"). Follow this section for new work on the hierarchy.
Documents (Sheets) are managed through a logical hierarchy in **PostgreSQL**:
- **Logical Assignment:**
    - **Bundle:** A logical grouping where the `BundleID` is `NULL` (the top-level container).
    - **Sheet:** A document that belongs to a Bundle (has a `BundleID`).
- **State Transitions (Promotion/Demotion):**
    - **Promotion:** A `Sheet` can be promoted to a `Bundle` by setting its `BundleID` to `NULL`.
    - **Demotion:** A `Bundle` can be demoted to a `Sheet` by assigning it a valid `BundleID`.
- **Constraints:**
    - **The Invariant:** Every document must be either a `Bundle` or a `Sheet`.
    - **No Deep Nesting:** A document cannot have a parent that is also a child. All hierarchies are strictly 1-level deep.
- **Positional Indexing:** Every sheet must carry a `SheetOrder` integer to preserve sequence within its current logical group.
- **Re-assembly:** The system must support "Virtual Assembly," where a PDF can be generated on-the-fly by stitching together High-Res assets based on their current logical hierarchy.

## 5. Intelligence Pipeline
Each individual sheet undergoes an asynchronous processing pipeline:
1. **OCR:** Extract text from the page.
2. **Metadata Extraction:** Identify **Date**, **Correspondent**, and **Document Type**.
3. **Inheritance:** Sheets inherit metadata from their parent Bundle unless unique/conflicting data is found on the sheet.
4. **Tagging:** Automatically apply tags based on extracted entities.

## 6. Persistence & Synchronization
Data must be saved following the **Single Source of Truth** principle:
1. **Storage:** Assets are stored in **SeaweedFS**.
2. **Relational Storage:** Metadata, hierarchy, provenance, and tags are stored in **PostgreSQL** (ensuring ACID compliance).
3. **Search Projection:** Upon successful PostgreSQL commit, the document metadata and OCR text are synchronized to **Apache Solr** via the **Transactional Outbox pattern**.

