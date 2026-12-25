# ING-12: where ingestion time goes

Measured 2026-12-25 for ISSUE-18, ING-12, ING-13 and STOR-6, on the dev machine (Windows, 32 logical processors; Podman VM with 32 processors and 16 GB). The harness was a throwaway project outside the repo running copies of `Scrinium.Core` and `Scrinium.Ingestion`, against its own Tika 4.3.0 and SeaweedFS 4.58 containers. **These are measurements of one machine, not targets.** Whole uploads were timed after the work was built (last section).

## Cutting pages

Milliseconds for all pages of a file, second run of two. QPDF 12.2.0 is the copy in the Gotenberg image, run in a Linux container, process start and file writes included; the others ran in one Windows process, writing nothing.

| File | Pages | PDFsharp (today) | PDFium | QPDF | Thumbnails (today) |
|---|---:|---:|---:|---:|---:|
| 10050-medicare-and-you.pdf | 128 | 2,540–2,570 | 146–194 | 126 | 557–573 |
| cms855i.pdf | 26 | 121–156 | 48–61 | 63 | 136 |
| CMS10106, cms-l564e, cms1696, cms40b-e | 2–3 | 2–15 | 4–8 | – | 16–27 |
| generated: 500 text pages, one shared font | 500 | 49 | 153 | 84 | 2,650 |
| generated: 2,000 text pages, one shared font | 2,000 | 176 | 836 | 244 | 8,597 |
| generated: 60 scanned pages, 63 MB | 60 | 78 | 157 | 61 | 1,214 |

- PDFsharp's time depends on the file: slow on the booklet, fast on simple files. PDFium is never slow.
- Sizes are within 7% of PDFsharp's, so D19's storage measurement still holds.
- **Same result:** on all 165 CMS pages, PDFium's cut pages have the same text and number of annotations as the original page. Rendered at 1,000 px, at most 0.05% of the pixels differ (PDFsharp and QPDF: none).
- **The OCR text layer** (`OcrTextLayer`, PDFsharp) could be written into all 165 PDFium-cut pages, and its word was found again.
- **A PDF without a readable cross-reference table** (3 pages, `startxref` broken by hand) is rejected as damaged today, because PDFsharp can't open it. PDFium cut all 3 pages with their text and annotations.
- **PDFs locked against editing** (owner password only, AES-128 and AES-256) are cut by both.

## Storing renditions

256 files (the booklet's thumbnails and page PDFs), through the AWS SDK:

| Uploads at once | 1 | 4 | 8 | 16 | 32 |
|---|---:|---:|---:|---:|---:|
| Time | 17.5 s | 4.4 s | 2.2 s | 1.2 s | 0.7 s |

Most of the 68 ms per file is Podman's port forwarding on Windows: a 16 KB `PUT` took a median of 45 ms or more from Windows and 2 ms inside the VM. Expect a smaller gain where the worker and the store share a Linux server, and a larger one where the store is remote.

## OCR

Generated 300 DPI pages, 50 dense lines with speckles, through the `ocr` preset:

| | Time per page |
|---|---:|
| Tika, 1 page at a time | 2.4–3.4 s |
| Tika, 4 at once, 4 forks | 0.71–0.79 s |
| Tika, 8 at once, 8 forks | 0.46 s (0.66 s on the first, cold run) |
| Tesseract alone, 1 at a time | 1.9–2.0 s |
| Tesseract alone, 8 at once | 0.28 s |

- Tika's image already sets `OMP_THREAD_LIMIT=1`, the right setting for parallel pages, and has the fast language models.
- **Handing Tesseract a decoded image (a PIX) saves little:** an uncompressed page took 1,862–1,871 ms against 1,880–1,949 ms as PNG, and starting Tesseract with its models takes about 130 ms. What a direct call would save is Tika's share, about 0.5 s a page or more. It needs a new package and our own isolation, so it is not planned.

## A full Tika

With one fork and `pipes.maxWaitForClientMillis` = 500, three OCR requests at once gave one 200 and two **429** with `Retry-After: 1`. Tika's default is to wait 60,000 ms for a free fork before it answers 429. Its default number of forks is about half the cores, at most 4 (`max(1, min((cores - 2) / 2, 4))`), and its sizing rule is `numClients × 2 + 2 ≤ cores` ([Tika docs](https://tika.apache.org/docs/4.0.x/pipes/cpu-sizing.html)).

## After building ISSUE-18, ING-12 and STOR-6

Measured 2026-12-25 on the same machine.

**Forks and memory.** Own Tika 4.3.0 container with `docker/tika/tika-config.json` and only `numClients` changed, as many requests at once as forks, a generated 300 DPI page with 50 dense lines and speckles. Time: two runs of 4 pages per fork, after a warm-up. Memory: the highest sum of the processes' resident memory during a separate run, so pages they share are counted more than once.

| Forks | Time per page | Server | Largest fork | Largest Tesseract | All together |
|---:|---:|---:|---:|---:|---:|
| 4 | 0.72 s, 0.71 s | 328 MB | 432 MB | 135 MB | 2,471 MB |
| 8 | 0.44 s, 0.46 s | 403 MB | 420 MB | 135 MB | 4,603 MB |
| 12 | 0.41 s, 0.38 s | 424 MB | 422 MB | 135 MB | 6,850 MB |

**A whole upload.** A generated 24-page scan (33 MB, pages as above) through the API into the dev stack, one run each, times from the upload's timeline. "Before" is the new code with `Processing:Ocr:Concurrency` and `Processing:UploadConcurrency` at 1, which works like the old code; "after" is the defaults (4 and 16).

| Stage | Before | After |
|---|---:|---:|
| Split | 4.3 s | 1.8 s |
| Extract | 0.9 s | 0.6 s |
| Ocr | 65.3 s | 19.9 s |
| Attach | 0.2 s | 0.2 s |
| **Upload to done** | **70.7 s** | **22.5 s** |

That is 2.7 s a page before and 0.83 s after in the Ocr stage.
