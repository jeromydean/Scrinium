# Sample document set (TEST-5)

`.\docker\seed-sample-data.ps1` loads a synthetic document set into the dev stack through the API, exactly as user
uploads (validation, conversion, rendering, text extraction, OCR, indexing). With `-OutputFolder` it writes the same
documents to a folder instead, to load into another system and compare. Everything is generated from a seed (default
1): the same seed gives the same set. How to run it is in `docker/README.md` "Sample data"; the design is in
`docs/tasks/TEST-5.md`.

Every document is synthetic. Every page holds the word `scriniumsample`; every medical page says
"SYNTHETIC SAMPLE - NOT A REAL PATIENT RECORD", and patient ids look like `SYN-MRN-000003`. People, companies and
addresses come from the Bogus library, so they look real but are made up.

## What is in it

- **Documents 1 to 100, the core**, are hand-designed and the same at any count of 100 or more: the planted search
  targets below, 12 synthetic patients, the scans, and every format at least twice. A count under 100 takes the first
  documents of the core, and the target counts below then don't hold.
- **Documents 101 and up, the background**, are generated: the same kinds and vocabulary, without any core target.
- **Half business, half medical.** Business: invoices, purchase orders, delivery notes, service agreements, meeting
  minutes, status reports, policies, letters, specifications, inspection reports, price lists, work logs. Medical:
  intake forms, visit notes, lab results (LOINC codes, H/L flags), imaging reports, discharge summaries (ICD-10),
  referral letters, prescriptions, insurance claims.
- **Formats**, at the default 1,000: PDF 787, DOCX 105, XLSX 38, TXT 25, RTF 11, ODT 10, ODS 9, PPTX 4, ODP 3, and 10
  scans (3 TIFF, 3 JPEG, 2 PNG, 2 image-only PDF), all in the core. `-ScanShare 0.1` makes 10% of the background scans
  too, for an OCR load test. `-Fast` makes every background document a one-page PDF with a text layer instead (no
  conversion, no OCR), for a quick demo set of millions of bundles; the core stays as it is.
- **Bundles.** Related documents are uploaded into one bundle (for example a purchase order, its delivery note and its
  invoice): about 0.77 bundles per document (774 at 1,000).
- **Uploaders.** About 60% are uploaded as `user`, 40% as `admin`.
- **File properties.** Most PDFs and Office files have a title, author and created date (2023-01 to 2026-11); about 10%
  have none, which exercises the title fallback.

## Types, tags, statuses and dates

Only loading adds these; an export doesn't have them. They come from the seed too, so the same set always gets the same
labels. The script creates the lists it needs, as `admin`, and changes nothing that exists. A name that is archived, or
that belongs to the other kind of tag, is reported and left out.

- **Document types:** Invoice, Order, Contract, Correspondence, Report, Form, Minutes and notes, Policy,
  Specification, Price list, Clinical note, Test result, Prescription, Claim. About 10% of the bundles get none.
- **Tags**, one or two on about 60% of the bundles: Urgent, Archive copy, Needs signature, Paid, Unpaid, Confidential,
  2026 review, Follow-up. Paid and Unpaid are only on invoices.
- **Access tags**, on about 35% of the bundles, chosen by the kind of the bundle's first document (table below).
  `scrinium-users` keeps Read, so `user` and `admin` still see everything, while the department users see only what was
  routed to them.
- **Statuses** (WORK-1), for four types; the script creates the statuses and gives them to the types:
  - Invoice: Received, In review, Approved, Paid, Rejected.
  - Order: Open, Partly delivered, Delivered, Canceled.
  - Contract: Draft, In review, Out for signature, Signed, Canceled.
  - Claim: Received, In review, Waiting for information, Settled, Rejected.

  A status never contradicts a tag: Paid means the status Paid, and Unpaid or Needs signature means one that is still
  open. "Since" shows the day the set was loaded.
- **Assigned to**: about 75% of the open and 35% of the closed documents of those types, to `user`, `admin` or a group. A group gets only documents its Access tag lets it
  change, so nothing is assigned to someone who can't open it.
- **Document, due and expiry dates.** Every bundle has a document date, the one printed in the text. Invoices are due 30 days and
  orders 14 days after it, as printed; other due dates lie from 12 days before to 40 days after the day of loading, so
  some documents are overdue. Contracts expire 1 to 3 years after their date, and some have. About 6% of the documents
  without statuses are also assigned, with a due date.
- **Upload dates**, spread over the last 190 days (`-SpreadDays`, 0 to 730; 0 keeps the real dates): more towards today,
  few on weekends, within working hours. Newest first therefore doesn't follow the document number.

The server alone sets the upload date, and no API can change it. So the seeder changes the dates afterwards in the local
dev database: the sheets, the upload job and its events, all by the same amount. The search index can't notice that, so
the seeder then asks for a rebuild of the index and waits for it. Failed uploads keep their real dates.

### Access tags and who sees what

| Access tag | Goes on | Gives | May be removed by |
|---|---|---|---|
| Finance review | invoices, purchase orders | `finance` Write | `finance` |
| Engineering review | specifications, inspection reports | `engineering` Write | `engineering` |
| Contract review | service agreements | `legal` Write, `finance` Read | `legal` |
| Clinical review | visit notes, lab results, imaging reports, discharge summaries | `clinical` Write, and Read after the tag is removed | `clinical` |
| Claims processing | insurance claims | `claims` Write; `clinical` may add the tag | `claims` |
| External audit | some invoices, service agreements and policies, also beside a review tag | `auditors` Read | only people with Manage |

Sign in as one of these (password `password`) to show the filtering: `accountant` (`finance`), `engineer`
(`engineering`), `lawyer` (`legal`), `clinician` (`clinical`), `claims` (`claims`), `auditor` (`auditors`), `manager`
(`finance` and `legal`, so both sets together) and `outsider` (no group, sees nothing). A dev stack from before
2026-12-26 lacks the newer users: Keycloak imports the realm only on its first start, so reset the stack and load again.

## Planted search targets

Each needle word is on exactly one page of the whole set, at any count.

| Search | Finds | What it tests |
|---|---|---|
| `scriniumsample` | every bundle (774 at 1,000) | the marker; the seeder's index check |
| `zephyrine` | document 12, page 7 of 40 | a hit deep in a long PDF |
| `brindlewick` | document 37, page 20 of 32 | a hit deep in a long PDF |
| `quillmarrow`, `thistlegrove` | documents 3 and 81 (PDF) | a word in a text PDF |
| `vantorquel` | document 52 (TIFF, frame 2 of 3) | OCR text is indexed |
| `marlowfen` | document 55 (JPEG) | OCR text is indexed |
| `glimmerholt` | document 90 (image-only PDF, page 2) | OCR text is indexed |
| `ostrevane` | document 16 (XLSX, sheet 2) | converted spreadsheet text is indexed |
| `caldryth` | document 27 (PPTX, slide 2) | converted slide text is indexed |
| `pellucine`, `ambervault`, `rookesbury` | documents 8 (DOCX), 75 (ODT), 66 (RTF) | converted document text is indexed |
| `"pending final countersignature by both parties"` | documents 9, 33, 58 | phrase search |
| `zoe`, `bronnimann` | documents 30 (DOCX) and 71 (TXT), "Zoë Brönnimann-Lefèvre" | accent folding |
| `E11.9` | documents 5, 13, 17, 34 | a diagnosis code |
| `A1c` | document 19 (lab result flagged H) | a lab test |
| `metformin` | documents 18, 77 | a drug name |
| `approved` / `postponed` | documents 44 and 45 differ only in this word | ranking |
| a core patient's id (`SYN-MRN-000001` to `SYN-MRN-000012`) or last name (e.g. `Vandersloot`) | that patient's 3 to 6 documents | a patient's history across bundles |

Document 100 has the same bytes as document 21 under another name (dedup reuses the stored file; it still gets its own
bundle). The exact list, with pages, is written as `expected-searches.json` by an export.

About 30% of the background PDFs and scans, picked at random from the seed, carry a barcode at the bottom right of a page
(mostly page 1; ING-8): Code 128 or Code 39 with the document's reference number, Code 128 with a tracking number
(`TRK` and 12 digits), a QR code with an `https://example.com/documents/…` address, a Data Matrix with a lot number, or an
EAN-13 or ITF-14 number. The core documents (1 to 100) and Office and text files have none. The value isn't printed beside
the code, so a tracking number is found only through its barcode. `manifest.csv` lists every barcode; an earlier export
gets the new columns, and the changed files, on its next run.

Other good searches: an author name from a document's properties (the author filter), a created-date range such as
2024-01 to 2024-06, a reference number such as `INV-2025-000015`, or a file type in the type filter.

## Export mode, for benchmarking another system

`.\docker\seed-sample-data.ps1 -OutputFolder C:\export` needs nothing running and writes:

- `files/000001-001000/000001-<file name>` and so on: at most 1,000 files per folder, each named with its number and
  the file name Scrinium uploads it with.
- `manifest.csv`: one row per document with `number`, `path`, `original_file_name`, `format`, `content_type`, `bytes`,
  `sha256`, `pages`, `scanned`, `kind`, `industry`, `group` (the bundle group: its first document's number),
  `group_position` (1 creates the bundle), `uploader` (`user` or `admin`), `title`, `author`, `created` (ISO 8601 UTC)
  `patient_id`, `barcode_type`, `barcode_value` and `barcode_page` (empty for a document without a barcode). Import the
  groups as whatever the other system has (folders, cases) and attribute documents to two users.
- `expected-searches.json`: each planted target as `{ "query", "kind", "documents", "pages" }`, where `kind` is `word`,
  `phrase`, `accent`, `ocr`, `converted`, `patient` or `code` and `pages` maps a document number to its pages. Score
  the other system's results against it.
- `README.txt` (seed, count, versions, totals) and `export.json` (which set the folder holds).

A second run with the same seed skips files that are already there with the size and SHA-256 the manifest records; a
larger `-Count` extends the export. Another seed is refused unless `-Force`, which deletes only the export's own files.

The same seed always gives the same text files. Upgrading Bogus or changing the generator changes the set; the golden
test in `tests/Scrinium.DocumentGenerator.Tests` says so when it happens.