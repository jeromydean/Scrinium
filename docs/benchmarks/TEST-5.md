# TEST-5: sample document set, measured

Run 2026-12-22 on the dev machine (Intel Core i9-14900HX, 32 GB RAM, Windows 11, Podman with WSL), against a freshly
reset dev stack (`down.ps1 -Volumes`, `up.ps1`), with the API, the Worker and the processing worker started with
`dotnet run` (Debug builds). The processing worker ran with its default **1 slot** (`Processing:Concurrency`). Seed 1,
scan share 0, `--max-in-flight` 200 (the default).

## Loading through the API

| Run | Result |
|---|---|
| `seed-sample-data.ps1` (1,000 documents, empty stack) | `Uploaded 1000, Ready 1000, Failed 0, Bundles 774, indexed 774, 3254 pages in 0:11:20 (88 docs/min, 286 pages/min)`, exit 0 |
| The same again | `Sample set already loaded: documents 1 to 1000 of seed 1.`, exit 0 |
| `-Count 1200`, then `-Count 1400 -MaxInFlight 20` killed at document 1,252 and run again | resumed after document 1,252, `Failed 0`; the index counted one bundle more than expected, which led to the interrupted-run allowance (see the spec's implementation notes) |
| After that fix, on a reset stack: `-Count 40 -MaxInFlight 3` killed at document 15, run again, then the default 1,000 | `Resuming after document 15.` ... `Uploaded 25, Ready 25, Failed 0, Bundles 30, indexed 30`; then `Uploaded 960, Ready 960, Failed 0, Bundles 774, indexed 774, 3112 pages in 0:10:47 (88 docs/min, 288 pages/min)`, exit 0 |

Uploads are not the bottleneck: the 200 in-flight slots fill within the first minute, then uploading follows
processing. The rate is steady at 86 to 90 documents (about 280 pages) a minute; the 10 scans (about 20 OCR pages)
didn't show as a dip.

**Extrapolation to 100,000 documents** (about 325,000 pages, about 1 GB of files): at 88 documents a minute with one
processing slot, about **19 hours**. Processing is single-slot; more slots or more processing workers should shorten
it roughly in proportion until PostgreSQL, SeaweedFS, Gotenberg or Tika limit it, which this run didn't measure.
Keycloak's dev realm ends a session after 10 hours, so such a run stops once with a token error and is resumed by
running the same command again.

## Search checks after loading

Every planted target in `expected-searches.json` was searched through `GET /api/search` as `devadmin`: each needle
word found exactly its one bundle on the expected page (pages are numbered across the bundle), including the OCR'd
TIFF, JPEG and image-only PDF and the converted XLSX, PPTX, DOCX, ODT and RTF; the phrase found 3, `E11.9` 4,
`metformin` 2, `A1c` 1, and every core patient's id and last name found exactly their bundles. The author and created
filters returned results, and all 12 content types appeared in the marker's results. **`zoe` and `bronnimann` found
nothing** (the accented spellings find both documents): page text is not accent-folded, follow-up SEARCH-20 (fixed 2026-12-22: both now find documents 30 and 71).

## Export mode

| Run | Result |
|---|---|
| `seed-sample-data.ps1 -OutputFolder <scratch>\export2` (nothing running) | `Written 1000 documents, 3254 pages, 10.2 MB in 0:00:08`, exit 0, 10.5 s including `dotnet run` |
| The same again | `Written 0 documents, 0 pages, 0.0 MB in 0:00:05 (1000 already there)`, exit 0 |

The SHA-256 of six files (PDF, TIFF, XLSX and three more) matched their manifest rows. Formats at 1,000: PDF 787,
DOCX 105, XLSX 38, TXT 25, RTF 11, ODT 10, ODS 9, PPTX 4, TIFF 3, JPEG 3, ODP 3, PNG 2; 511 medical and 489 business;
10 scans.

## Fast set with 16 processing slots (2026-12-24)

Same machine, Debug builds, `Processing__Concurrency=16`, one Worker, one processing worker, on a stack that already held
data. The seeder used to ask about 20 jobs a second, which capped any run at 1,200 documents a minute; it now goes on
while it finds finished jobs, and `-Uploads` sets how many files are sent at once.

| Run | Result |
|---|---|
| `-Count 2150 -Fast -Uploads 8`, resumed after document 150 | `Uploaded 2000, Ready 2000, Failed 0, Bundles 1680, indexed 1680, 2000 pages in 0:01:20 (1487 docs/min, 1487 pages/min)`, exit 0; no outbox delivery left waiting |

The 200 in-flight places stayed almost full, so processing, not uploading, set the rate. **Extrapolation to 100,000:**
about 70 minutes if the rate holds; a run that long was not measured.