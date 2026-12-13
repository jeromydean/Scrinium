# Scrinium Ingestion Rules

This document defines the mandatory workflow for any file entering the **Scrinium** system via the API.

## 1. Entry Point
- **Mode:** API-driven (Option C).
- **Payload:** A file upload request via REST.

## 2. Validation & Normalization
- **MIME Type Validation:** Only `application/pdf`, `image/jpeg`, `image/png`, and `image/tiff` are accepted.
- **Size Constraint:** Files must not exceed the configured maximum size (default: 50MB).
- **Normalization:** All valid incoming files must be converted to a standardized PDF format before further processing.

## 3. Splitting & Hierarchy Logic
Every multi-page document must be decomposed into a hierarchical structure:
- **Page Splitting:** The normalized PDF is split into individual pages.
- **Parent-Child Relationship:**
    - **Page 1** is designated as the **Parent Document**.
    - **Page 2 through $N$** are designated as **Child Documents** of the Parent.
- **Constraints:**
    - A document can only be a `Parent` or a `Child`.
    - A `Child` cannot have its own children (no deep nesting).
    - The hierarchy allows for "re-parenting" (moving a child to a different parent) in future operations.
- **Positional Indexing:**
    - Every page must carry a `PageOrder` integer (Parent = 1, Children = $2 \dots N$) to preserve original sequence.

## 4. Hierarchy & Organization
Documents are managed through a logical hierarchy in **PostgreSQL**:
- **Logical Assignment:**
    - **Parent Document:** A document where `ParentID` is `NULL`.
    - **Child Document:** A document where `ParentID` refers to another `DocumentID`.
- **State Transitions (Promotion/Demotion):**
    - **Promotion:** A `Child` can be promoted to a `Parent` by setting its `ParentID` to `NULL`.
    - **Demotion:** A `Parent` can be demoted to a `Child` by assigning it a valid `ParentID`.
- **Constraints:**
    - **The Invariant:** Every document must be either a `Parent` or a `Child`.
    - **No Deep Nesting:** A document cannot have a parent that is also a child. All hierarchies are strictly 1-level deep.
- **Positional Indexing:** Every page must carry a `PageOrder` integer to preserve sequence within its current logical group.
- **Re-assembly:** The system must support "Virtual Assembly," where a PDF can be generated on-the-fly by stitching together High-Res assets based on their current logical hierarchy.
## 5. Intelligence Pipeline
Once split, each page undergoes the following asynchronous pipeline:
1. **OCR:** Extract text from the page.
2. **Metadata Extraction:** Identify **Date**, **Correspondent**, and **Document Type** from the text.
3. **Inheritance:** Child documents inherit metadata from their Parent unless unique/conflicting data is found on the child page.
4. **Tagging:** Automatically apply tags based on extracted entities.

## 6. Persistence & Synchronization
Data must be saved following the **Single Source of Truth** principle:
1. **Storage:** Individual pages are saved as unique blobs in **SeaweedFS**.
2. **Relational Storage:** Metadata, hierarchy (Parent/Child/Order), and tags are stored in **PostgreSQL** (ensuring ACID compliance).
3. **Search Projection:** Upon successful PostgreSQL commit, the document metadata and OCR text are synchronized to **Apache Solr** for full-text search.

