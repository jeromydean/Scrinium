# STOR-6: Store a file's renditions in parallel

**PLAN item:** Backlog §2, STOR-6. **Status:** draft, written 2026-12-25, waiting for the user's review. Measurements: `docs/benchmarks/ING-12.md`.

**Goal:** The Split stage stores thumbnails and page PDFs several at a time, with a configurable limit.

**What exists:** `RenditionStore.PutAsync` stores two files per page, one after another. A 128-page PDF took 17.5 s that way on the dev machine and 1.2 s with 16 at once. Most of that delay comes from Podman's networking on Windows, so a Linux server gains less; remote storage gains more.

## Decisions (proposed; the user reviews them)

1. **New setting `Processing:UploadConcurrency`**, default **16**, at least 1.
2. **The limit is per worker process, shared by all its jobs,** like ING-12's OCR limit.
3. **Same files, keys and content types.** A retry overwrites what an earlier attempt stored, as today.
4. **The page count is still committed only after every file is stored.**
5. No new packages.

## Changes

1. **`ProcessingOptions.UploadConcurrency`**, validated when the worker starts.
2. **`RenditionUploadGate`** (new, `Services/Processing/`): a sealed singleton around a `SemaphoreSlim`. If ING-12 is done first, give `OcrGate` and this one a shared base instead of copying it.
3. **`RenditionStore.PutAsync`** (all pages) stores through the gate with at most `UploadConcurrency` at once. Each file is opened only when its turn comes, so open files stay within the limit. The first failure cancels the uploads that haven't finished and is the exception the stage throws.
4. **`SplitStage`** passes the gate.
5. **Docs:** the settings table in `docker/README.md`, and its "Sizing the processing worker" section if ING-12 has added it.

## Done when

- **`IngestionPipelineTests`** (or a new `RenditionStoreTests`; `InMemoryStorage` learns to hold uploads):
  - every page's thumbnail and page PDF is stored under its own key with the right bytes;
  - with a limit of 3, never more than 3 uploads run at once, and 3 do;
  - two calls sharing one gate stay within the limit together;
  - a failing upload fails the stage with its own exception, no upload is left running, and the retry succeeds;
  - cancelling stops the uploads.
- An invalid `Processing:UploadConcurrency` stops the worker at startup with a message naming the setting.
- Definition of done in AGENTS.md passes, container tests included.

**Files:** `RenditionStore.cs`, `SplitStage.cs`, `ProcessingOptions.cs`, the new gate in `src/Scrinium.Infrastructure/Services/Processing/`; `src/Scrinium.Processing/Program.cs`; tests as above.

**Out of scope:** renditions made on request (usually one or a few files), the S3 client's settings, batching or packing files.
