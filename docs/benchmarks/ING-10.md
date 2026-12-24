# ING-10: straightening pages for OCR

Run 2026-12-24 against `apache/tika:4.3.0-full` (Tesseract 5.5.0) with the dev stack's `ocr` preset, one request at a time. The harness was a throwaway console project outside the repo that ran the code that shipped (`PageCleaner`, `SkewEstimator`, `PageStraightener`). It continues the investigation in [OCR_SKEWED_SCANS.md](../OCR_SKEWED_SCANS.md), and changes several of its proposals.

Pages:
- **Forms:** eight pages of the public CMS PDFs in `samples/`, rendered at 300 DPI, scaled to 72% and turned on a dark navy background.
- **Synthetic text:** 40 lines of Arial (398 words) with several inks and papers, a shadow gradient, and pages of 1, 2 and 5 lines.
- **`rotated.pdf`:** the user's scan from the investigation (not in the repo).

**Words found** is the share of the reference's words that OCR returned. For the forms the reference is OCR of the same page untouched and full size, so the smaller text of the tilted pages alone costs a few percent.

## When Tesseract fails

Mean over the eight form pages, with the worst page in brackets:

| Tilt | Page as uploaded | Straightened copy |
|---:|---:|---:|
| 1° | 0.92 (0.83) | 0.93 (0.80) |
| 2° | 0.89 (0.71) | 0.92 (0.79) |
| 3° | 0.86 (0.70) | 0.92 (0.80) |
| 4° | 0.84 (0.64) | 0.92 (0.78) |
| 5° | 0.78 (0.61) | 0.92 (0.78) |
| 7° | 0.40 (0.17) | 0.92 (0.78) |
| 13° | 0.00 | 0.91 (0.80) |
| 75° | 0.00 | 0.91 (0.80) |
| 94° (on its side, 4° off) | 0.82 (0.65) | 0.91 (0.77) |

- **It is a cliff.** Up to 5° Tesseract loses words here and there; at 7° most are gone and from 8° nearly all. What is left then is little text, low confidence, or lines with a clear slope, so the first read itself shows that a page needs help. Measuring every page is unnecessary.
- **Contrast fails too.** Gray text (ink 150 on paper 220) on a dark background, tilted only 3°, gave **0 words**; its copy gave all of them.
- **Sideways pages report no slope**, so a page on its side that is also a few degrees off can't be noticed. Such pages always get a second read.

## Cleaning: why a local threshold

Words found on straightened copies of the synthetic page, tilted 15°:

| Page | Gray, not binarized | Fixed threshold 60% | Local mean |
|---|---:|---:|---:|
| ink 110 on paper 190 | 0.00 | 0.99 | 1.00 |
| ink 40 on paper 130 | – | **0.00** | 1.00 |
| ink 170 on paper 210 | – | **0.00** | 1.00 |
| shadow gradient | – | 0.62 | 1.00 |

(The gray column was measured at 12° to 20.6°.) The fixed 60% threshold of the investigation only suits white paper. A pixel is now black when it is below 85% of the mean around it. Two additions:
- **Pixels below 64 are always black.** Without this, the inside of a solid bar turns white and white-on-black titles are lost ("GENERAL INFORMATION" on `rotated.pdf`).
- **Dark corners are filled with white first**, or the rule above would keep them as black triangles.

`rotated.pdf` went from 0 words to 72, with all 14 contents entries read (as before with typing errors in single letters), measured at 20.6°.

## Measuring the angle

- The measured angle was within 0.1° of the true one on every page, from −8° to 200°, for 1 line of text as for a dense form.
- Scoring rows **and** columns finds the angle of sideways pages too. After turning by at most 45°, the text is upright, sideways or upside down, and Tesseract handles all of those. So every angle works, not only ±45°.
- **Sharpness** (best score over the median score): text 42 to 733, a photo-like picture 12, white noise 31, a blank page 0. The cutoff is 20.

## Choosing between the two reads

Word counts mislead: at 7°, two lines of 21 words came back as 27 broken pieces with a confidence of 91, and only 71% were right. The copy's read is therefore kept unless it has under 80% of the first read's letters (in words with a confidence of 60 or more). With the shipped rules, no page ended up worse by more than 0.01.

## Cost

Per second read of a Letter page: clean about 50 ms, measure 5 to 40 ms, turn 250 ms, write the PDF 15 ms, on one core; about 0.7 s for PDFium's render and 0.15 s for the child process to start; then OCR as usual (0.4 to 3 s). A 25-megapixel page took 1.1 s to clean, measure, turn and write. Pages read well the first time cost nothing extra.

## Known limits

- A page with a **dark shadow over one corner** can be read confidently except for the shadow (0.85 of the words, confidence 96, no slope). Nothing in the first read shows that, so it isn't read again. Reading every page twice would catch it at double the OCR time; the user decided against that (2026-12-24).
- A tilt under 2° is left alone; it costs about 1 to 5% of the words on dense forms.
- Real phone photos (perspective, curled paper) were not measured. Straightening turns a page; it doesn't undo perspective.
