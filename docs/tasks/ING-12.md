# ING-12: Read several pages by OCR at once

**PLAN item:** Backlog §3, ING-12 *(blocked by: ISSUE-18)*. **Status:** draft, written 2026-12-25, waiting for the user's review. Measurements: `docs/benchmarks/ING-12.md`.

**Goal:** A scan is read as fast as the Tika server allows, on any hardware, by changing settings and not code. A long scan no longer blocks every other upload.

**What exists:** `OcrStage` sends one page, waits, then sends the next, although Tika runs up to 4 forks. On the dev machine 4 at once took 0.7–0.8 s a page instead of 2.4–3.4 s. `Processing:Concurrency` is 1, so one long scan also holds up the whole worker (ING-7).

## Decisions (proposed; the user reviews them)

1. **Nothing sized to the hardware is hardcoded.** New setting `Processing:Ocr:Concurrency`, default **4** (Tika's own default limit), at least 1.
2. **The limit is per worker process, shared by all its jobs,** so more job slots don't multiply the load on Tika. Several workers add up; a full Tika then slows them down but loses nothing (ISSUE-18).
3. **A page counts from reading its PDF to writing its text layer,** so straightening child processes are limited too.
4. **The same steps per page, in the same order.** Only pages overlap. The stored text, words and layers are the same as today.
5. **Only the stage's own flow touches the database.** `ScriniumDbContext` isn't thread-safe; parallel work is limited to storage, OCR, straightening and the text layer.
6. **Tika's fork count stays Tika's default** in the dev stack. The sizing guide says how to raise it.

## Review question

**Raise the default `Processing:Concurrency` from 1 to 2?** *Recommended: yes.* With one slot, a small upload still waits for the whole scan before it, however fast OCR is. The cost is memory: a second job can hold a second source file and a second render child process.

## Changes

1. **`OcrOptions.Concurrency`**, validated when the worker starts (a clear error below 1).
2. **`OcrGate`** (new, `Services/Processing/`): a sealed singleton around a `SemaphoreSlim`, sized from the option; registered in the processing worker.
3. **`OcrStage.RunAsync`:**
   - Keep up to `Concurrency` pages of the job in flight, each started through the gate. Handle each page as it finishes: add its text to the batch, count it, report progress, commit the batch when it is due.
   - `ReportProgressAsync` gets the number of finished pages, so progress never goes back.
   - **When a page fails or Tika stays busy:** start no more pages, let the running ones finish, commit what was read, then rethrow or defer. Today a failure loses the uncommitted batch.
   - **When the lease is lost or the worker stops:** cancel the running pages, wait for them, commit nothing.
   - The lease arithmetic of ISSUE-18 decision 3 must still hold: a page's time in the queue for the gate counts, so renew the lease on the batch schedule even when no page has finished.
4. **Docs:**
   - `docker/README.md`: the settings table, and a new section **"Sizing the processing worker"** covering `numClients` (Tika's rule `numClients × 2 + 2 ≤ cores`), memory per fork (its Java heap plus Tesseract), `Processing:Ocr:Concurrency` × workers ≈ `numClients`, `Processing:Concurrency`, and that Tika must have CPU limits when it shares a server.
   - Give measured examples only. Measure 4, 8 and 12 forks on the dev machine, with memory per fork, and label anything beyond as untested.
   - `INGESTION.md` §1 (Ocr) and `docs/ARCHITECTURE.md` (processing worker).
   - `PLAN.md`: narrow ING-7 to what is left (a page cap per file; fairness when there are more long scans than slots).

## Done when

- **`IngestionPipelineTests`** (`FakePageOcr` learns to hold pages until the test releases them):
  - with a limit of 3, never more than 3 pages are read at once, and 3 are;
  - two jobs sharing one gate stay within the limit together;
  - pages that finish out of order are stored under their own index;
  - progress only goes up and ends at the page count;
  - a failing page keeps the pages that finished, and the retry reads only the rest;
  - a lost lease commits nothing more and leaves no page running;
  - a limit of 1 behaves as today.
- An invalid `Processing:Ocr:Concurrency` stops the worker at startup with a message naming the setting.
- **Container test:** a multi-page scan read with a limit of 4 gives the same texts as with 1.
- A before and after time for one long scan, as a whole upload in the dev stack, is added to `docs/benchmarks/ING-12.md`.
- Definition of done in AGENTS.md passes, container tests included.

**Files:** `OcrStage.cs`, `OcrOptions.cs`, new `OcrGate.cs` in `src/Scrinium.Infrastructure/Services/Processing/`; `src/Scrinium.Processing/Program.cs` and `appsettings.json`; tests as above.

**Out of scope:** calling Tesseract without Tika, changes to OCR settings or languages, a page cap (ING-7), detecting the hardware and sizing automatically.
