# ISSUE-18: A busy Tika must never cost a page its text

**PLAN item:** Backlog §3, ISSUE-18. **Status:** draft, written 2026-12-25, waiting for the user's review. Measurements: `docs/benchmarks/ING-12.md`. Do this before ING-12.

**Goal:** When Tika is full or briefly unavailable, uploads wait and then continue. No metadata, text layer or OCR text is given up because Tika was busy.

**What is wrong today:**
- **429.** When every Tika fork stays busy, Tika answers `429 Too Many Requests` with `Retry-After` (seen in the benchmark). `TikaOcr` and `TikaExtractor` treat it like any other 4xx and throw `ExtractionFailedException`, which the stages read as "this file can't be read":
  - `OcrStage` stores `""` as the page's OCR text, and a page read by OCR is never planned again.
  - `ExtractStage` stores the file without metadata or without its text layers.
  - The second read of a crooked page (ING-10) is dropped.
- **Open circuit breaker.** After enough failures (Polly's defaults: 10% of at least 100 requests in the sampling window) the HTTP client stops calling Tika for 5 s and throws `BrokenCircuitException`. That is not an `HttpRequestException`, so `ExtractStage.IsRetryable` misses it and stores the file without metadata and text. 429s count as failures there too, so a full Tika can open the breaker.
- **Timeouts cross.** Tika waits up to 60 s for a free fork, then parses for up to 60 s. The client gives up after 90 s, so a request that waited long can time out although Tika would have answered.

Found by reading the code and by measuring Tika's answers; no lost text has been seen in the dev stack.

## Decisions (proposed; the user reviews them)

1. **Busy is not a failure.** Waiting for Tika uses up none of the job's attempts.
2. **Wait briefly, then release the job.** The client sends the request again after `Retry-After` for up to 45 s. If Tika is still full, the stage gives the job back for 30 s (`StageOutcome.Deferred`), as Attach does when it waits for another upload.
3. **45 s fits the lease.** In the worst case an OCR batch runs a third of the 10-minute lease, then one page needs two reads (45 s + 90 s each) and a straightening (up to 2 min): 9.8 minutes.
4. **Tika answers sooner that it is full:** `pipes.maxWaitForClientMillis` = 20000. Then 20 s of waiting and 60 s of parsing fit in the client's 90 s.
5. **`numClients` stays unset here;** ING-12 covers sizing.
6. No new packages, no schema change. Texts already lost are not repaired (development phase; reset the dev stack if it matters).

## Changes

1. **`ExtractorBusyException`** (new, `Extraction/Tika/`): sealed, derives from `Exception`. It must not derive from `HttpRequestException` or `ExtractionFailedException`, whose handlers would swallow it.
2. **`TikaRequest.SendAsync`** gets a `TimeProvider`; `TikaExtractor` and `TikaOcr` take one in their constructors.
   - On 429: wait for `Retry-After` (seconds or a date; 1 s when it is missing or invalid, at most 15 s), rewind the content and send it again as a new request. Stop once the next wait would end more than `BusyWait` (45 s) after the first try, and throw `ExtractorBusyException`.
   - The content must be seekable (`ArgumentException` otherwise); every caller passes a `MemoryStream`. Resend from the position it started at.
   - Translate `BrokenCircuitException` to `HttpRequestException`, keeping it as the inner exception, so every caller retries it.
   - Requests stay marked `DisableRetry`; only a 429, which Tika sends before it parses anything, is sent again.
3. **`HttpResilience.Finish`:** the circuit breaker doesn't count a 429 to a request marked `DisableRetry`. Other clients keep their behavior.
4. **`ExtractStage` and `OcrStage`** catch `ExtractorBusyException`, log a warning and call `IIngestionJobRepository.DeferAsync` with `IngestionRetry.WaitForExtractor` (new, 30 s). They return `Deferred`, or `LeaseLost` when it returns `false`.
   - `ExtractStage` must not treat the exception as "can't be read" (its two `catch` filters).
   - `OcrStage` commits the pages it has read before it defers, so they aren't read again.
   - Update the summary of `StageOutcome.Deferred`: it no longer only means waiting for another job.
5. **`docker/tika/tika-config.json`:** `pipes.maxWaitForClientMillis` = 20000. Containers must be restarted to pick it up; say so in the task's notes.
6. **Docs:** `INGESTION.md` §1 (Extract, Ocr, Retries), the settings table in `docker/README.md` "Tika (extraction)", the XML comments on `TikaOcr` and `HttpResilience`, and the "Standard resilience" row in `docs/ARCHITECTURE.md`.

## Done when

- **`TikaOcrTests` and `TikaExtractorTests`** (`FakeTika` learns to give a sequence of answers and headers; `FakeTimeProvider`):
  - 429 then 200 returns the page, and both requests carry the same body;
  - the wait follows `Retry-After` in seconds and as a date, and falls back to 1 s without one;
  - 429 until the limit throws `ExtractorBusyException`;
  - an open circuit gives an `HttpRequestException`;
  - 422, 404, 5xx and other 4xx behave as before (existing tests unchanged).
- **`HttpResilienceTests`:** many 429s to `DisableRetry` requests don't open the circuit; many 503s still do.
- **`IngestionPipelineTests`:**
  - a busy extractor in Extract, and in Ocr, leaves the job at its stage with its attempts unchanged and due again in 30 s, and the next run stores the text;
  - pages read before OCR became busy are kept and not read again;
  - a busy second read (ING-10) defers instead of keeping the poor first read;
  - no page is stored with an empty text because Tika was busy.
- **`TikaConfigTests`** checks the new value, and that it plus the parse limit is below `HttpResilience.OcrAttemptTimeout`.
- **Container test:** with a Tika of one fork and a short wait, four OCR requests at once all return their text.
- Definition of done in AGENTS.md passes, container tests included.

**Files:** `src/Scrinium.Infrastructure/Extraction/Tika/`, `Http/HttpResilience.cs`, `Services/Processing/ExtractStage.cs`, `OcrStage.cs`, `StageOutcome.cs`; `IngestionRetry` in `Scrinium.Core`; `docker/tika/tika-config.json`; tests as above.

**Out of scope:** reading pages in parallel (ING-12), Gotenberg's client, a repair of texts lost earlier.
