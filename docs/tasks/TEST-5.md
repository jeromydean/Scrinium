# TEST-5: Sample document set for the dev stack

**PLAN item:** TEST-5 (done 2026-12-22, see `docs/HISTORY.md`). **Status:** implemented 2026-12-22 (open questions answered by the user 2026-12-22; default of 1,000 documents with a count override, mixed formats, moving `SyntheticOfficeFiles`, keeping all of it as one task, the Bogus package, an export-to-folder mode for benchmarking other systems, and a 50/50 business/medical share, set by the user 2026-12-22). Deviations are listed under "Implementation notes" at the end.

**Goal:** One command fills a running dev stack with realistic, obviously synthetic documents in the formats Scrinium accepts (mostly PDF, plus Office, text and image files): 1,000 by default and any number with `-Count` (for example 100,000 overnight). They go through the real ingestion path (API upload, processing worker, Gotenberg conversion, Tika text and metadata, OCR, Worker indexing), so the search screen, filters, viewer and (later) the processing screen have varied data to work on. The same seed always gives the same set, and the run reports how fast the system processed it.

**Decisions already made (don't revisit):**
- **One task.** Everything below is built and verified as one task, TEST-5, not split into parts (the user, 2026-12-22).
- **Through the API.** Every document is uploaded with `POST /api/documents/upload` and a real dev token. Nothing is written straight to PostgreSQL, SeaweedFS or OpenSearch. The point is to exercise validation, staging, conversion, splitting, text extraction, OCR, metadata and indexing exactly as a user upload would.
- **Mixed formats** (the user, 2026-12-22). This gives UI-17's file type filter and type badges real values, exercises the conversion path (original kept beside its PDF) and image wrapping, and lets DOCX and TXT carry real accented text. The shares are below.
  - The legacy binary formats (DOC, XLS, PPT) are left out: they would need hand-written OLE2 files.
  - Each file's name extension and declared content type match its format, as `UploadValidator` requires.
- **`SyntheticOfficeFiles` moves into production code** (approved by the user 2026-12-22, for this task). The copies in `tests/Scrinium.Containers.Tests/` and `tests/Scrinium.Ingestion.Tests/` are merged into one public static class, `src/Scrinium.Ingestion/Conversion/SyntheticOfficeFiles.cs`, and both test copies are deleted. Their tests use the moved class. If the two copies differ, the merged class keeps every method of both. `SyntheticDocx` stays as it is.
- **Generated, not checked in.** The PDFs are built in code from a fixed seed (the default is `1`). The same seed gives byte-identical text PDFs; scans may differ in JPEG bytes between machines. No binaries go in git and there are no licensing questions. The git-ignored `samples/` folder with the cms.gov files stays separate and isn't used.
- **Count: 1,000 by default, overridable** with `-Count` / `--count` (any number from 1 up). The user set this 2026-12-22, after an estimate that 100k would take hours to process and that OCR has to stay small.
- **A hand-designed core plus generated background documents.** Documents 1 to 100 are the *core*: the planted search targets, the synthetic patients and the scans, the same for every count of 100 or more. A count under 100 takes the first documents of the core, and the planted-target guarantees then don't hold. Documents 101 and up are *background*: varied documents built from the same kinds and vocabulary, with none of the core's planted words, phrase or patients.
- **Scans stay few.** Every scan needs OCR on every page, so only the core has scans (about 10: TIFF, JPEG and PNG images plus a few image-only PDFs), whatever the count. `--scan-share <0..1>` (default 0) also makes that share of background documents scans, for an OCR load test.
- **Export mode** (the user, 2026-12-22): the same set can be written to a folder instead of uploaded. This lets the user feed the identical documents into another system and compare. It needs no stack, no tokens and no API. It uses the same corpus, seed and count, so a folder export and a Scrinium upload with the same arguments hold the same documents.
- **Started by its own script** (`seed-sample-data.ps1`), not an `up.ps1` switch. Like the UI live check, it needs the dev stack, API, Worker and processing worker running. ID `TEST-5`.
- **Mixed, fictional content** (Scrinium is general-purpose). Across the whole set, half is general business and half is medical (healthcare as one example industry, added at the user's request 2026-12-22; the share was changed from 25% to 50% by the user the same day). The 50% medical share is fixed, with no option. People, companies, clinics and addresses come from Bogus (see below), so they look real but are generated. No real organizations or providers on purpose, and no real PHI/PII.
- **Medical documents are obviously synthetic.** Every medical page carries the line "SYNTHETIC SAMPLE - NOT A REAL PATIENT RECORD". Patient ids have the form `SYN-MRN-000123` (the core's patients are `000001` to `000099`, background patients `100000` up) and insurance ids the form `SYN-INS-…`. Patients have made-up names, and their birth dates are no earlier than 1940 and no later than 2020, and are never real people's. Public code systems (ICD-10 diagnosis codes, LOINC lab codes, common drug names) may be used as they are, because they identify nothing.
- **Bogus for realistic details** (package approved by the user 2026-12-22, for this task).
  - **Where it goes:** `Bogus` (MIT) in `Scrinium.DocumentGenerator` and `tests/Scrinium.DocumentGenerator.Tests` only, never in the API or the workers. Pin the newest stable version at implementation time exactly (no floating version), add its notice to `third-party/`, and add it to AGENTS.md's pre-approved list with that scope.
  - **What it makes:** people (authors, clinicians, patients), company and clinic names, addresses, phone numbers, emails, product and line-item names, and amounts.
  - **What stays our own:** the document kinds, layouts and wording, the medical code lists (ICD-10, LOINC, drugs) and every planted target, in `SampleVocabulary`. Bogus's lorem text is never used, because search needs English words.
  - **Seeding:** one `Faker` per document, seeded from (seed, document number) with `UseSeed`, and our own `Random` for structure seeded the same way.
  - **Reference date:** every Bogus date call gets the fixed reference date 2026-11-30, so nothing depends on the clock.
  - **Version:** the set is stable for a given Bogus version. Upgrading Bogus changes the set, which is accepted while breaking changes are allowed.
  - **Names:** Bogus names can match a real business by chance; this is accepted (the user, 2026-12-22). Medical documents stay obviously synthetic through the banner and the `SYN-` ids.
- **No other new packages.**
  - Text PDFs are built with `SyntheticPdf`, which gets document info (see below).
  - Office and text files are built with `SyntheticOfficeFiles`.
  - Scans use the rendering code `Scrinium.Ingestion` already has: PDFium through `PdfPageRenderer` for the JPEGs, SkiaSharp for PNG, LibTiff.NET for TIFF, and PDFsharp through `PdfImagePage` for image-only PDFs.
  - `Scrinium.DocumentGenerator` already references `Scrinium.Ingestion` and gets no package reference of its own.
- **Built for long runs.**
  - Documents are generated one at a time as they're uploaded, never all held in memory.
  - Each document can be built from the seed and its own number alone.
  - A progress file lets an interrupted run continue where it stopped.
  - Uploads pause while too many jobs are still processing.
  - The run reports documents and pages per minute.

**The set:**

| Aspect | Core (documents 1 to 100) | Background (101 and up) |
|---|---|---|
| Formats (as text, not scans) | Every format at least twice: PDF about 65, DOCX 10, XLSX 5, TXT 3, and PPTX, ODT, ODS, ODP and RTF 2 to 3 each. Each kind uses formats that suit it: letters, policies, contracts and visit notes as DOCX; price lists, lab result tables and claim line items as XLSX; plain notes and logs as TXT; a project status report as PPTX | PDF about 65%, DOCX 12%, XLSX 5%, TXT 3%, PPTX, ODT, ODS, ODP and RTF about 1% each; the rest of the 100% is PDF |
| Business kinds (about 10) | invoice, purchase order, delivery note, service agreement, meeting minutes, project status report, policy, letter, technical specification, inspection report. Each kind has a title pattern, a vocabulary and realistic lines: reference numbers like `INV-2025-0042`, amounts, dates, addresses, parties. About 50 documents | Same kinds; about 50% of the background |
| Medical kinds (about 8) | patient intake form, visit note, lab results (a table of tests with LOINC codes, values, units, reference ranges and H/L flags), imaging report (findings, impression), discharge summary (diagnoses as ICD-10 codes, medications, follow-up), referral letter, prescription, insurance claim/explanation of benefits (CPT-style line items, billed, allowed and paid amounts). 3 fictional clinics, about 6 fictional clinicians. About 50 documents | Same kinds, more clinics and clinicians; about 50% of the background |
| Synthetic patients | 12, each in 3 to 6 documents across different bundles and dates (for example an intake, then labs, imaging and a discharge summary). A search for a patient's name or `SYN-MRN-…` id returns that patient's history, which is useful test data for records later (REC-1, UI-24) | About two patients per 40 background documents (about one per 10 medical documents), each in about 1 to 20 documents |
| Bundles | About 75 bundles. Most hold one document; about 15 hold 2 or 3 related ones, appended with the upload's `bundleId` field. Business examples: an invoice, its purchase order and its delivery note. Medical examples: an encounter's visit note, lab results and prescription. A group's documents have consecutive numbers | Same ratio, about 0.75 bundles per document |
| Pages | Mostly 1 to 3, some 4 to 12, and 3 long ones of 25 to 40 pages. About 260 pages (261 for seed 1) | Mostly 1 to 3, some 4 to 12, about 1 in 200 of 25 to 60 pages; about 4 pages per document on average |
| Scans (no text layer) | About 10, mixed business and medical, made by drawing a page as a text PDF and rendering it at about 300 DPI (longer side 3508 px for A4, grayscale). The Ocr stage reads every page (about 0.4 to 2 s per page, ING-3). At least one needle word sits only on a scanned page, so a search for it proves OCR text is indexed. The mix:<br>• 3 multi-page TIFFs (2 to 3 frames, 1-bit CCITT G4 like a fax, e.g. a faxed referral letter)<br>• 3 JPEGs (quality 75, like a phone photo of a receipt or delivery note)<br>• 2 PNGs<br>• 2 image-only PDFs (JPEG pages wrapped with `PdfImagePage`, 1 to 3 pages) | None, unless `--scan-share` is set (then split the same way) |
| Uploader | About 60% as `devuser` and 40% as `devadmin`, each with their own token. This gives two values for `uploaded_by` and different ACL tokens. Both users share `role_user`, so both see everything; real ACL variety waits for SEC-1 | Same split |
| File metadata | Most PDFs get an `/Info` dictionary (Title, Author, Subject, Keywords, Creator, Producer, CreationDate, ModDate). Authors come from about 12 names, so the author filter has values. CreationDate is spread over 2023-01 to 2026-11, so the created filter is useful. About 10% have no `/Info`, which tests the title fallback ("Document <n> · <file name>") | Same, with about 40 authors |
| File names | Kebab case with the kind and reference and the format's extension, e.g. `invoice-INV-2025-0042-alder-finch.pdf`, `price-list-2025-q3.xlsx`. A few are long, and a few contain spaces and parentheses. Every name passes `UploadValidator` | Same patterns. Reference numbers are unique across the set |
| Planted search targets | (0) Medical: one ICD-10 code (e.g. `E11.9`) on a known set of discharge summaries and visit notes; one lab test flagged high on exactly one lab report; one drug name on exactly 2 prescriptions. (1) Every page holds the marker `scriniumsample`. (2) About 10 needle words, each on exactly one page of one document (e.g. `zephyrine` on page 7 of the longest report), for checking hit pages and snippets. (3) One exact phrase on 3 known documents. (4) Reference numbers and document-number-like integers. (5) A pair of documents that differ in one word, for ranking. (6) One document uploaded twice with identical bytes, to exercise dedup. (7) An accented name (e.g. `Zoë Brönnimann-Lefèvre`) in one DOCX and one TXT, and only there, so searches for `zoe` and `bronnimann` test accent folding. (8) A needle word that sits only in an XLSX cell, and one that sits only on a PPTX slide | Only the marker. The core's needle words, phrase, patient names and ids never occur, so their hit counts stay exact at any count |

`uploaded_at` is the server's time, so all uploads share one day. Spread dates come from the file's CreationDate.

**Rough scale** (the run measures the real figures):
- **Size.** 1,000 documents is about 4,000 pages. 100,000 is about 400,000 pages and roughly 10 GB in SeaweedFS, plus the database and the index.
- **Speed.** The per-step figures (ING-1, ING-3, ING-5; the render child process start was never measured) suggest roughly 0.5 to 1 s per text document per processing slot.
- **Time.** That puts 1,000 documents at about 5 to 15 minutes and 100,000 at about 4 to 8 hours.
- **OCR.** The core's scans add about 20 pages of OCR (about 1 minute).
- **Conversion.** Gotenberg adds about 0.1 to 0.35 s per Office or text file (CONV-1), for about 30% of the documents.

**Changes:**
1. **`SyntheticPdf` gets document info.** A new overload, `CreateDocument(IReadOnlyList<IReadOnlyList<string>> pages, SyntheticPdfInfo info)`, writes an `/Info` dictionary (all strings go through `EscapeText`; dates in PDF format `D:YYYYMMDDHHmmSSZ`) and references it from the trailer. The existing overload is unchanged. New record `SyntheticPdfInfo` with optional properties (Title, Author, Subject, Keywords, Creator, Producer, Created, Modified as `DateTimeOffset?`).
2. **`SampleCorpus` (pure).**
   - `SampleCorpus.Document(int seed, int number)` builds document `number` (from 1) from the seed and its number alone. Each document uses its own `Random` and its own Bogus `Faker`, both seeded from (seed, number), with no clock (Bogus dates use the fixed reference date) and no GUIDs.
   - `SampleCorpus.Enumerate(int seed, int count, double scanShare = 0)` yields documents 1 to `count` lazily.
   - A `SampleDocument` holds:
     - the number and file name;
     - the uploader (`SampleUploader.User`/`Admin`);
     - its group: a group number, and whether it is the group's first document (the first creates the bundle; the rest append to it);
     - the pages' lines and a `SyntheticPdfInfo?`;
     - `Scanned` and `PageCount`.
   - `SampleDocument.Bytes()` returns the PDF; nothing else needs the bytes.
   - The core's fixed parts (planted targets, patients, which documents are scanned or grouped) live in a `SampleCore` table. Our own kinds, wording, code lists and planted words live in `SampleVocabulary`; generated names, addresses and amounts come from Bogus through a small `SampleFaker` wrapper, which holds the seeding and the reference date in one place.
3. **Office and text files.** `SyntheticOfficeFiles` is moved and merged as decided above. Where the seeder needs it and a method lacks it, document properties (title, author, created date; `Docx` already has an overload) are added for XLSX and PPTX. Non-ASCII text is kept as UTF-8 (TXT with a BOM). `SampleDocument` gets a `Format` (`SampleFormat` enum: Pdf, Docx, Xlsx, Pptx, Odt, Ods, Odp, Rtf, Txt, Tiff, Jpeg, Png) that sets the extension, the content type (from `ContentTypes`) and the writer `Bytes()` uses.
4. **Scans.** In `Scrinium.Ingestion/Rendering`, `PdfImagePage` gets `CreateDocument(IReadOnlyList<PdfImagePageSpec> pages)`, which writes one PDF with one image page per entry, sharing `AddImage` and the content stream code with `Create`. The new record `PdfImagePageSpec(PdfImage Image, double PageWidth, double PageHeight)` is in its own file. `Create` is unchanged. In the generator, `SampleScanner.Scan(byte[] textPdf)` renders every page with `PdfPageRenderer.RenderImages`, turns the JPEGs into `PdfImage`s (`/DCTDecode`, `/DeviceGray`) and calls `CreateDocument`. `SampleScanner` also writes the image formats from the same rendered pages: `Jpeg` (one page), `Png` (one page, re-encoded with SkiaSharp) and `Tiff` (every page as a 1-bit CCITT G4 frame with LibTiff.NET, thresholded at mid-gray). `SampleDocument.Bytes()` calls it for documents marked `Scanned`.
5. **`SampleSeeder` (the I/O).** It takes a typed `HttpClient` for the API, the two bearer tokens, a `TimeProvider` and an `ISeedProgressStore`.
   - **Uploads.** Documents go in number order as multipart (`file`, plus `bundleId` for an append, using the bundle id from the group's first `202`), with a parallelism of 4. Appends wait for their group's first upload.
   - **Backpressure.** At most `--max-in-flight` jobs (default 200) may be neither `Ready` nor `Failed`; uploading pauses until some finish. In-flight jobs are polled with `GET /api/documents/uploads/{jobId}`, oldest first, about 20 a second.
   - **Progress.** After each `202`, the store records the highest number whose upload and every earlier upload were accepted, plus the bundle ids of groups still open. The default store writes `artifacts/seed/progress-<seed>.json`, a folder git already ignores.
   - **Resume and idempotency.** At start:
     - A progress file for the same seed that already reaches `count` prints "sample set already loaded" and exits 0.
     - One that stops short continues after its last number. This covers an interrupted run, and also a larger `count` later, which extends the set: 1,000 now, then `-Count 100000` adds documents 1,001 and up.
     - If the progress file's first bundle no longer exists (`GET /api/bundles/{id}/sheets` gives 404, e.g. after `down.ps1 -Volumes`), the file is stale and the run starts again from 1.
     - With no progress file, a search for `scriniumsample` that finds anything prints "sample documents exist from a run without progress; pass -Force" and exits 1.
     - `--force` ignores and replaces the progress file. Text PDFs are byte-identical, so their source files are reused through dedup, but new bundles are made.
   - **Reporting.** Every 100 documents, and every 30 s, it prints one line: `uploaded 3400/10000, ready 3150, failed 2, in flight 248, 212 docs/min (850 pages/min), ETA 0:31`.
   - **End of run.**
     - It waits until no job is in flight.
     - It then checks that a search for `scriniumsample` (as admin) counts as many bundles as the whole set made, including parts loaded by earlier resumed runs.
     - It prints a summary: `Uploaded 1000, Ready 998, Failed 2, Bundles 750, indexed 750, 4012 pages in 0:09:41 (103 docs/min, 414 pages/min)`.
     - It lists up to 20 failure reasons.
   - **Stall timeout.** If no job finishes and no upload is accepted for `--stall-timeout` (default 10 min), the run stops with exit 1. This replaces a total timeout, which can't suit both 100 and 100k documents.
   - **Exit codes.** 0 means all good. 1 means an upload or a job failed, the index count didn't match, the run stalled, or the stack has sample documents without progress. 2 means bad arguments.
6. **`seed` command in `Scrinium.DocumentGenerator`**: `seed [--api http://localhost:5233] [--count 1000] [--seed 1] [--scan-share 0] [--max-in-flight 200] [--stall-timeout 10m] [--force] [--output <folder>]`. The tokens come from the environment variables `SCRINIUM_SEED_USER_TOKEN` and `SCRINIUM_SEED_ADMIN_TOKEN`, never from arguments, so they don't show in process lists. `--output` switches to export mode (change 8): nothing is uploaded, and the API, the token variables, `--api`, `--max-in-flight` and `--stall-timeout` are not used (passing one of those options with `--output` gives exit 2). Argument parsing lives in `SeedOptions.Parse` (pure; exit 2 with usage on a bad value).
7. **`docker/seed-sample-data.ps1`** passes `-Count` (default 1000), `-Seed`, `-ScanShare`, `-MaxInFlight`, `-Force`, `-Api` and `-OutputFolder <path>` (as `--output`) through. With `-OutputFolder` it skips the token and API steps below and needs nothing running; `dotnet run` without `--no-build` then, so it also works on a machine that hasn't built yet.
   - It gets both tokens with `get-dev-token.ps1 -Quiet` (`devuser`, `devadmin`), sets the two variables for the child process only, and runs `dotnet run --project src/Scrinium.DocumentGenerator --no-build -- seed ...`.
   - Dev tokens expire after a few minutes, which a long run outlives, so it refreshes them. The seeder takes a token provider instead of fixed strings. For long runs the script gives it the `-Raw` refresh token through `SCRINIUM_SEED_*_REFRESH_TOKEN`, and the seeder refreshes against Keycloak's token endpoint (`--token-url`) shortly before each token expires.
   - It checks that the API answers first and, if it doesn't, says which services to start, as `ui-live-check.ps1` does.
   - It reports the exit code.
8. **Export mode (`SampleExporter`).** It writes the documents through a small `ISampleFileSink` (the real one writes to disk; tests use an in-memory one).
   - **Files.** Each document goes to `<folder>/files/<block>/<number:D6>-<file name>`, where `<block>` is `000001-001000`, `001001-002000` and so on, so no folder holds more than 1,000 files at 100k. The number prefix keeps names unique. The identical-bytes duplicate (planted target 6) is written twice under two names, as it is uploaded twice.
   - **`manifest.csv`.** One row per document: `number`, `path` (relative), `original_file_name`, `format`, `content_type`, `bytes`, `sha256`, `pages`, `scanned`, `kind`, `industry` (business/medical), `group` (bundle group number), `group_position` (1 = creates the bundle), `uploader` (user/admin), `title`, `author`, `created` (ISO 8601 UTC, empty when the file has no metadata) and `patient_id` (medical only). It is written with a CSV writer that quotes values; no string concatenation of fields. Another system can import the groups (as folders, cases or whatever it has) and attribute documents to two users.
   - **`expected-searches.json`.** Written with `JsonSerializer`: each planted target as `{ "query": ..., "kind": "word|phrase|accent|ocr|converted|patient|code", "documents": [numbers], "pages": {number: [pages]} }`, from `SampleCore`, so any system's search results can be scored against them. For `count < 100` it holds only targets whose documents are all in the set.
   - **`README.txt`.** The command line, seed, count, scan share, generator version (assembly informational version), Bogus version, the generation time (only here, so files stay identical) and how many documents, pages and bytes were written.
   - **Resume.** A document whose file already exists with the size and SHA-256 its manifest row records is skipped. The manifest is rewritten at the end in number order. A folder holding a `manifest.csv` from another seed or scan share gives exit 1 unless `--force`, which deletes `files/`, the manifest, `expected-searches.json` and `README.txt` (and nothing else) first. A non-empty folder with no `manifest.csv` gives exit 1 and is never touched.
   - **Reporting.** Progress every 1,000 documents (`written 41000/100000, 2.1 GB, 1850 docs/min`) and a summary line (`Written 1000 documents, 4012 pages, 38.2 MB in 0:00:42`).
   - **Exit codes.** 0 means written; 1 means a refused folder or a write error (message with the path); 2 means bad arguments.
9. **Docs:**
   - A "Sample data" section in `docker/README.md`: how to run it, the count override, resuming, the reset recipe (`down.ps1 -Volumes`, `up.ps1`, seed) and the rough scale above.
   - A short `docs/SAMPLE_DATA.md` that lists the planted targets and good queries to try (the marker, each needle word with its document and page, the phrase, a patient, an author, a date range). It also describes export mode: the folder layout, the manifest columns and `expected-searches.json`, for benchmarking another system.
   - `docs/benchmarks/TEST-5.md` with the measured run: machine, processing worker slots, the summary line, and an extrapolation to 100k.

**Done when:**
- `SyntheticPdfTests`:
  - The new overload writes an `/Info` object that the trailer points to, and the `PdfStructure` check still passes (offsets, `/Size`).
  - Each set field appears escaped, and dates are in `D:` format.
  - Unset fields are left out.
  - `(`, `)`, `\` and `ü` in a title are escaped like page text.
  - The old overload's output is byte-identical to before.
- `PdfImagePageTests`:
  - `CreateDocument` with 3 entries gives a PDF that PDFium (`PdfPageRenderer.Open`) reads as 3 pages of the given sizes, each drawing its image.
  - An empty list throws `ArgumentException`, and a null list `ArgumentNullException`.
  - `Create`'s existing tests still pass.
- `SampleScannerTests`:
  - A 2-page text PDF becomes a 2-page PDF of the same page size whose content streams hold no text operators (`Tj`/`TJ`) and one `/DCTDecode` image each.
  - A TIFF with 2 frames that LibTiff.NET reads back as 1-bit G4.
  - A JPEG and a PNG that SkiaSharp decodes at the expected size.
  - Every output passes `FileSignature.Matches` for its type.
- **Moved `SyntheticOfficeFiles`:**
  - The tests that used either copy pass against the moved class.
  - No `SyntheticOfficeFiles.cs` remains under `tests/`.
  - New tests: accented text round-trips in DOCX (`word/document.xml`) and TXT (UTF-8 with a BOM).
  - XLSX and PPTX document properties are written when given.
- New test project `tests/Scrinium.DocumentGenerator.Tests` (added to `Scrinium.slnx`, xUnit v3 as in AGENTS.md):
  - `SampleCorpusTests`:
    - **Determinism and streaming:**
      - The same seed gives byte-identical text PDFs, and another seed gives different ones.
      - `Document(seed, n)` equals the `n`th document of `Enumerate`.
      - `Enumerate` is lazy (taking 5 of a count of 1,000,000 returns at once).
      - `count` is respected (1,000, plus 1 and 0 as edge cases), and a negative count or a `scanShare` outside 0..1 throws `ArgumentOutOfRangeException`.
    - **Core (count 1,000, checked on the metadata and lines, not the bytes, except where a header is checked):**
      - The core is identical at counts 100 and 1,000.
      - Every page holds the marker.
      - Each needle word occurs on exactly one page of the whole set.
      - The phrase is on exactly 3 documents.
      - The planted ICD-10 code, the high-flagged lab test and the drug name occur on exactly the stated documents.
      - There is exactly one identical-bytes duplicate.
      - 8 to 12 documents are scans (TIFF, JPEG, PNG and image-only PDF as stated), both business and medical, all in the core, and at least one needle word is only on a scanned page.
      - Each core patient appears in 3 to 6 documents.
    - **Whole set at 1,000:**
      - Medical share is 45% to 55% (exactly 50 in the core).
      - Every page of a medical document holds the "SYNTHETIC SAMPLE - NOT A REAL PATIENT RECORD" line, and every patient id matches `SYN-MRN-\d{6}`.
      - About 10% have no info, and authors and dates are within the stated ranges.
      - Page counts are within bounds, and the core has 3 long documents.
      - Bundle groups: a group's documents have consecutive numbers, its first comes first, and group sizes are 1 to 3.
      - Reference numbers are unique.
      - Every file name with its declared content type passes `UploadValidator.Validate`, and so does a sample of 50 documents' file headers, covering every format.
      - Format shares are within the stated ranges, and every format appears at least twice in the core.
      - The accented name occurs only in the stated DOCX and TXT.
      - The XLSX-only and PPTX-only needle words occur only there.
      - No background document contains a core needle word, the phrase, or a core patient's name or id.
      - No core needle word, phrase or core patient name can come out of Bogus. This is checked over the whole set at 1,000, not only the background.
      - **Clock independence:** building documents with Bogus's own clock (`Bogus.DataSets.Date.SystemClock`) set to two different dates, and with the current culture set to `de-DE`, gives byte-identical text PDFs. The test restores both afterwards, and its class is in a non-parallel test collection, because both are process-wide.
      - **Pinned version:** a golden test holds the file names and SHA-256 of 5 fixed documents' text bytes. A Bogus upgrade or a generator change breaks it on purpose, and the test's message says to update the values and note the change in the task notes.
    - **Scan share:** `scanShare: 0.1` at 2,000 makes 8% to 12% of the background scanned.
  - `SeedOptionsTests`:
    - The defaults are count 1000, seed 1, scan share 0, max in flight 200 and stall timeout 10 min.
    - Each option parses.
    - A count of 0 or less, an unknown option and a bad duration each give exit 2 with the usage text.
  - `SampleExporterTests`, using the in-memory sink, plus one test with a real temp directory:
    - At count 1,000, it writes 1,000 files plus the duplicate's second name into `000001-001000/`, and at count 1,001 the last one goes into `001001-002000/`.
    - Manifest rows match the documents: size, SHA-256 of the written bytes, format, content type, group and position.
    - A value with a comma, a quote and a newline round-trips through a CSV reader.
    - `expected-searches.json` parses back into the planted targets, and at count 50 it leaves out targets beyond the set.
    - A second run with the same arguments writes nothing new.
    - A file with wrong bytes is rewritten.
    - A different seed gives exit 1 without `--force`. With `--force`, only the export's own files are removed (a `notes.txt` the user put there survives).
    - A non-empty folder with no manifest gives exit 1 and is left untouched.
    - Export makes no HTTP calls (no handler is registered, and a call would fail the test).
    - Export with `--api` or `--max-in-flight` gives exit 2 (in `SeedOptionsTests`).
  - `SampleSeederTests`, using `RecordingHttpMessageHandler`, an in-memory `ISeedProgressStore`, `FakeTimeProvider` and no network:
    - The multipart request has `file` and the right content type.
    - An append carries the first upload's `bundleId`.
    - Each document uses its uploader's bearer token.
    - Jobs in flight never exceed `max-in-flight`.
    - Polling stops at `Ready`.
    - A `Failed` job is counted and printed, the run goes on, and it gives exit 1 at the end.
    - A `400` upload gives exit 1.
    - **Progress:**
      - It is written after each accepted upload.
      - A partial progress file resumes after its last number, keeping an open group's bundle id for appends.
      - One that reaches `count` prints "already loaded" and gives exit 0 without uploading. A larger `count` continues after the recorded number.
      - A stale one (first bundle 404) restarts from 1.
      - Marker hits with no progress file give exit 1 unless `--force`.
    - The stall timeout gives exit 1.
    - An index count mismatch gives exit 1.
    - A token near expiry is refreshed before the next request.
- **Export for real:** `.\docker\seed-sample-data.ps1 -OutputFolder <scratch>\export` with the stack stopped.
  - It exits 0 with 1,000 documents.
  - Spot checks:
    - A PDF, a DOCX, a TIFF and an XLSX from the folder open in their usual apps.
    - The SHA-256 of 5 files matches the manifest.
    - The manifest opens in Excel.
  - A second run writes nothing new.
  - The time and size go into `docs/benchmarks/TEST-5.md`.
- **Run for real:**
  - Reset the dev stack (`down.ps1 -Volumes`, `up.ps1`) and start the API, Worker and processing worker.
  - `.\docker\seed-sample-data.ps1` (1,000 documents) exits 0 with `Failed 0`. A second run prints "already loaded".
  - `-Count 1200` then extends the set. Interrupted with Ctrl+C and started again, it resumes, and it ends with the index count matching 1,200 documents' bundles.
  - In the desktop app:
    - Searching a needle word finds its one document.
    - The needle on a scanned page is found too, which shows that OCR text is indexed.
    - The XLSX and PPTX needles are found, which shows the converted text is indexed.
    - `zoe` and `bronnimann` find the accented DOCX and TXT.
    - The file type filter shows every format.
    - A core patient's id finds 3 to 6 documents.
    - The author and created filters return results.
  - The summary line, the run time and the extrapolation go into `docs/benchmarks/TEST-5.md`.
- The Definition of done in AGENTS.md passes. Container tests aren't needed, because no persistence, outbox, OpenSearch or storage code changes.

**Files:**
- Moved: `tests/Scrinium.Containers.Tests/SyntheticOfficeFiles.cs` and `tests/Scrinium.Ingestion.Tests/SyntheticOfficeFiles.cs` become `src/Scrinium.Ingestion/Conversion/SyntheticOfficeFiles.cs` (both test copies deleted), with new `tests/Scrinium.Ingestion.Tests/SyntheticOfficeFilesTests.cs` and the moved class's users updated
- `src/Scrinium.Ingestion/Rendering/SyntheticPdf.cs`, new `SyntheticPdfInfo.cs`, `PdfImagePage.cs`, new `PdfImagePageSpec.cs`; `tests/Scrinium.Ingestion.Tests/SyntheticPdfTests.cs`, `PdfImagePageTests.cs`
- New in `src/Scrinium.DocumentGenerator/Samples/`: `SampleExporter.cs`, `ISampleFileSink.cs`, `FileSampleFileSink.cs`, `ManifestCsv.cs`, `ExpectedSearch.cs`, `SampleCorpus.cs`, `SampleCore.cs`, `SampleDocument.cs`, `SampleFormat.cs`, `SampleUploader.cs`, `SampleVocabulary.cs`, `SampleFaker.cs`, `SampleScanner.cs`, `SampleSeeder.cs`, `ISeedProgressStore.cs`, `FileSeedProgressStore.cs`, `SeedProgress.cs`, `SeedOptions.cs`, `DevTokenProvider.cs`; `Program.cs` (the `seed` command)
- `src/Scrinium.DocumentGenerator/Scrinium.DocumentGenerator.csproj` (Bogus, pinned); new `tests/Scrinium.DocumentGenerator.Tests/`, `Scrinium.slnx`; `third-party/` (Bogus notice); `AGENTS.md` (Bogus in the pre-approved packages, scoped to the generator and its tests)
- New `docker/seed-sample-data.ps1`; `docker/README.md`; new `docs/SAMPLE_DATA.md`; new `docs/benchmarks/TEST-5.md`
- Copy: `UploadValidatorTests.cs` (pure tests), `OpenSearchSearchServiceTests.cs` (fake HTTP handler), `docker/ui-live-check.ps1` (stack readiness checks, token handling)

**Out of scope:**
- `src/Scrinium.Client`, `src/Scrinium.Desktop`, the API's search code and `PLAN.md` while UI-17 is in progress (another session is changing them). The seeder makes its own HTTP calls instead of extending `ScriniumApiClient`.
- Speeding up ingestion. This task measures it; a slow step becomes its own PLAN item.
- DOC, XLS and PPT (legacy binary formats), and failed uploads for the future processing screen (follow-up once API-2 exists).
- Making scans look real (skew, noise, stains, handwriting). They are clean renders.
- Non-ASCII text in PDFs (`SyntheticPdf` replaces it with `?`); accented text comes from the DOCX and TXT files instead.
- Different ACLs per document (needs SEC-1), and backdated `uploaded_at`.
- Search benchmark volumes (`search-benchmark.ps1` covers millions of sheets straight into OpenSearch).

**Implementation notes (2026-12-22):**
- **Names.** The document-info record is `SyntheticDocumentInfo` (in `Scrinium.Ingestion/Rendering`), shared by PDFs and the Office files, not `SyntheticPdfInfo`. Text PDFs come from a new `SyntheticPdf.CreateTextDocument(pages, info)`, not a `CreateDocument` overload, because the old `CreateDocument` draws colored test pages with a large page number; its output is unchanged (test `CreateDocument_Pages_HasNoInfoAndTheSameTrailerAsBefore`). Bytes are made by `SampleWriter.Bytes(document)`, not `SampleDocument.Bytes()`, so the record stays plain data.
- **Measured scale.** At 1,000 documents (seed 1): 3,254 pages, 10.3 MB, 774 bundles; the core has 261 pages and 79 bundles. Background documents average about 3.3 pages, not 4, and nearly all are small text files, so 100,000 documents are about 1 GB, not 10 GB. Uploader split 58% `devuser`. Measured speeds are in `docs/benchmarks/TEST-5.md`.
- **Bogus's clock.** Bogus 35.6.5 marks its global `Date.SystemClock` obsolete, so the generator pins `DateTimeReference` on every `Faker` as well, and the clock-independence test sets the global clock by reflection instead of suppressing the warning.
- **Export folder.** It also holds `export.json` (seed, scan share, generator version), which says which set the folder holds; a folder without it is never written to. Manifest rows are appended as files are written, so an interrupted export resumes, and the manifest is rewritten in number order at the end. The identical-bytes duplicate is document 100 itself (a copy of document 21 under another name), so an export of 1,000 has 1,000 files, not 1,001. "Export makes no HTTP calls" holds by construction: `SampleExporter` takes no `HttpClient`.
- **Interrupted runs.** A stop can land after the API accepted an upload but before the seeder recorded it; the resumed run uploads that document again and makes its bundle twice (seen in the live run: 1,097 indexed against 1,096). The progress file therefore also records `Started` (highest upload started), `Baseline` (sample bundles indexed before a forced run, kept when a forced run is resumed) and `ExtraBundles`. The index check allows exactly the bundles that may have been made twice and fails when any bundle is missing. Tests: `RunAsync_ResumeAfterUploadsCutShort_AllowsOnlyTheirBundlesTwice`, `RunAsync_ResumedForcedRun_CountsTheBundlesIndexedBeforeIt`, `RunAsync_ForcedRun_RecordsTheBaselineAndTheStartedUploads`.
- **Tokens.** `DevTokenProvider` reads each token's expiry from its JWT `exp` claim and renews it 60 s before. The dev realm ends a session after 10 hours, so a longer run stops with a token error and resumes when run again.
- **Background patients.** Two patients per window of 40 background documents (`SampleCorpus.PatientWindow`), each in roughly 1 to 20 documents.
- **`.gitignore`.** Its `samples/` rule (the ING-1 measurement files) matched `src/Scrinium.DocumentGenerator/Samples/` too, case-insensitively; it is anchored to the repository root (`/samples/`).
- **Lab results** list each test once per draw; a long report lists "Repeat draw n" blocks instead of the same test twice in a row.
