# UI-23a: Home, first version, and sample data that fills it

**PLAN item:** Backlog §1 "Features": UI-23a, split from UI-23. **Status:** built 2026-12-25. Written 2026-12-25.

**Goal:** The rail's Home opens a dashboard with key figures, a chart of documents added per week by type, recently added documents and the user's uploads. The sample data script gives documents types, tags, Access tags and upload dates spread over half a year, so a dev stack shows a full dashboard.

**The picture:** `design/ui-revamp/ui-23a-home-light.png` and `ui-23a-home-dark.png`. The page's content is the target. The top bar and status bar in them come from the older concept: leave the app's own as they are.

Two slices, in this order. Each passes the Definition of done by itself.

| Slice | Result |
|---|---|
| 1. Sample data | `seed-sample-data.ps1` loads types, tags, Access tags and spread upload dates |
| 2. Home | The Home screen |

## Decisions already made (don't revisit)

By the user, 2026-12-25:

1. Home ships without saved searches. Those widgets, "Recently opened", tasks, and adding or arranging widgets stay in UI-23.
2. The chart is part of this version, drawn with LiveCharts.
3. The sample data script feeds the chart and also seeds document types, Tags and Access tags.
4. **The server alone sets the upload date.** Nothing about it is exposed for the chart: no API parameter, no setting, no development-only switch. The audit log and retention will rely on that date. The seed tool changes the dates in the local dev database afterwards, then has the search index rebuilt. No code outside `Scrinium.DocumentGenerator`, its tests and the script knows about it.

## Settled while writing (the user checks these in the review)

5. **The app still starts on Search.** Home as the start screen is decided with UI-23, when saved searches make it personal.
6. **No API, mapping or schema change, and no new package.**
7. **A week starts on Monday**, as in the API's histogram (`UploadHistogramSpan`).
8. **The current week is marked "so far"** in its tooltip, because it is always incomplete.
9. **Home's requests count as searches** on System status (`SearchActivityFilter`). Accepted; the 5 minute cache keeps it small.

---

## Slice 1: Sample data

All in `Scrinium.DocumentGenerator` and `docker/seed-sample-data.ps1`. Loading only: export mode (`-OutputFolder`) stays exactly as it is, and so do the documents' text, names and numbers. `SampleCorpusStabilityTests` must pass unchanged.

### Types, tags and Access tags

New pure class `SampleLabels`: from a `SampleDocument` and the seed it returns the type name, Tag names and Access tag names. It is deterministic, so a resumed or extended run gives the same labels. Only the document that creates a bundle gets them; the API refuses them when appending.

- **Document types,** from `SampleKind`:

  | Type | Kinds |
  |---|---|
  | Invoice | Invoice |
  | Order | PurchaseOrder, DeliveryNote |
  | Contract | ServiceAgreement |
  | Correspondence | Letter, ReferralLetter |
  | Report | StatusReport, InspectionReport, TechnicalSpecification, ImagingReport, DischargeSummary, LabResults |
  | Form | IntakeForm, InsuranceClaim, Prescription |
  | Minutes and notes | MeetingMinutes, WorkLog, VisitNote |
  | Policy | Policy, PriceList |

  About 10% of bundles get no type, so "No type" has something to show.
- **Tags:** Urgent, Archive copy, Needs signature, Paid, Unpaid, Confidential, 2026 review, Follow-up. About 60% of bundles get one or two. Paid and Unpaid only go on invoices, never both.
- **Access tags,** on about 15% of bundles, one each:

  | Access tag | Grants | Removed by |
  |---|---|---|
  | Finance review | `finance`: Write | `finance` |
  | Engineering review | `engineering`: Write | `engineering` |

  They only add access: the default group keeps Read, so the seeder's index count stays right. In the dev realm `admin` and `accountant` are in `finance`, `user` and `engineer` in `engineering`. So "Routed to me" has documents for all four, and `accountant` and `engineer` see only what was routed to them.

Before the first upload the seeder, as `admin`, reads the three lists and creates what is missing, matching by name. Nothing existing is changed. When a name exists but is archived, or the name belongs to the other kind of tag, it prints one line and leaves that label out. It finds the two groups through `/api/principals`, and registers them with `POST /api/principals/groups` when they aren't known yet. The dev `admin` has the roles for the lists (`records-manager`, `access-admin`).

### Upload dates

- **New option** `-SpreadDays <n>` (`--spread-days`), 0 to 730, default 190: 26 full weeks and a little more. 0 keeps the real dates. It can't be used with `-OutputFolder`.
- **`SampleUploadDate`,** pure: from the seed, the document's group and the number of days it returns how far back the upload is. More documents towards today, few on weekends, times within working hours, never in the future. The group's later documents follow its first within three days. It doesn't depend on `-Count`, so extending a set keeps the shape.
- **How the dates are written:** the seeder collects finished (`Ready`) jobs and, in batches of up to 500, moves each one back in one transaction:
  - the job's sheets: those with its `BundleId`, `UploadedBy` and exact `UploadedAt`,
  - the job's `UploadedAt`, `CreatedAt` and `UpdatedAt`, and its `IngestionJobEvents.At`, all by the same amount, so stage times stay true and System status's uploads per day fills too.

  Failed jobs keep their dates. Only the seeder's own job ids are touched.
- **Boundary:** an interface `IUploadDateStore`, implemented with the EF model that `Scrinium.Infrastructure` already has. Tests of the seeder use a fake.
- **Connection:** the script builds it from `.env`, as `up.ps1` does, and passes it in `SCRINIUM_SEED_DATABASE`, never as an argument. The tool refuses a database host other than `localhost` or `127.0.0.1`. The script refuses to spread dates when `-Api` isn't local: use `-SpreadDays 0` there.
- **Search index:** it learns the dates from a rebuild. After the last batch the seeder asks for one (`POST /api/admin/search-index/rebuilds`), waits for it to finish and then runs its index check. If a rebuild is already running (409) it waits for that one and asks again, because the running one may have read old dates.
- **Resuming:** `SeedProgress` also records the spread and the accepted jobs whose dates aren't written yet, and whether a rebuild is due. A run stopped at any point finishes both next time, also when every document is loaded already. A different spread than before is refused like a different scan share: pass `-Force`.

### Done when (slice 1)

- Tests: `SampleLabelsTests` (deterministic, shares, Paid and Unpaid never together), `SampleUploadDateTests` (range, never in the future, weekends, growth, groups in order, independent of the count), `SampleSeederTests` (missing lists created once, existing ones reused, archived name skipped, labels only on a bundle's first document, dates written for ready jobs only, rebuild asked for once, resume after a stop before dating and before the rebuild), `SeedOptionsTests`.
- A container test for the date store against real PostgreSQL: moves the right sheets, job and events, and leaves another upload in the same bundle alone. `.\docker\container-tests.ps1` passes.
- Run on a fresh stack (`.\docker\down.ps1 -Volumes`, `.\docker\up.ps1`, the three services, `.\docker\seed-sample-data.ps1`), and seen to work:
  - exit code 0, and a second run says "already loaded",
  - `GET /api/search/facets` with `uploadedFrom` 25 weeks before this Monday gives 26 weekly buckets, none empty,
  - at least four types have documents, and "Routed to me" has a count for `user` and for `admin`,
  - the planted searches in `docs/SAMPLE_DATA.md` still find what the table says.
- `docs/SAMPLE_DATA.md`, `docker/README.md` "Sample data" and the script's header describe the labels, the option and why the index is rebuilt.

### Watch out (slice 1)

- Resetting deletes everything in the dev stack: say so in the notes and ask the user before doing it.
- Newest-first order no longer follows the document number in the sample set. That is intended.
- With `-Fast -Count 1000000` the rebuild takes a while. Print its progress, and let the stall timeout look at the rebuild's progress, not at uploads.
- Live checks that count tags or types on a shared stack may trip over the seeded ones. Fix the check to look at its own documents only.

---

## Slice 2: Home

### What it shows

| Part | Content | Click |
|---|---|---|
| Greeting | "Good morning / afternoon / evening, <name>" | |
| Documents you can see | Total of the blank search | Search without filters |
| Added this week | This week's count; "412 by you" below | Search, uploaded this week |
| Processing now | Uploads in progress | Processing, In progress |
| Routed to me | Only for people with a routed Access tag; otherwise four figures fill the row | Search with "Routed to me" |
| Failed uploads | Warning colours only when above 0 | Processing, Failed |
| Documents added per week, by type | Stacked columns, last 26 weeks | Search, that type and week |
| Recently added | The 6 newest documents, with thumbnails | Opens the document; "Show all" goes to the search |
| Your uploads | The 5 newest, with stage and progress or the reason they failed | "Processing" opens Mine |

### Requests

All existing calls of `IScriniumApiClient`. At most 9 per load, not more than 4 at once.

| Call | Gives |
|---|---|
| `SearchAsync`, blank, newest first, limit 6 | Total visible, Recently added |
| `SearchAsync`, uploaded this week by me, limit 1 | "by you" |
| `SearchAsync`, `RoutedToMe`, limit 1 | Routed to me; skipped without routed tags |
| `ListUploadsAsync(Mine)`, limit 5 | Your uploads, and `Counts` for the two upload figures |
| `GetSearchFacetsAsync`, uploaded from 25 weeks before this Monday | Weekly totals, this week's count, counts per type |
| The same with one type, for each of the four most common types | The four stacks |

- **Each part loads and fails by itself.** A failed part shows a short message and "Try again"; the rest stays. The four type calls fail together with the chart.
- **Cached for 5 minutes.** Showing Home again within that time asks for nothing. F5 on Home and a finished upload reload it. Signing out clears it and cancels what is running, so nothing of one person is ever shown to the next.
- While parts of "Your uploads" are in progress and Home is visible, that part alone refreshes the way the Processing screen does.

### The chart

- **Stacks:** the four most common types by count over the 26 weeks (ties by name), then "Other". Other is the week's total minus the four, never below 0 (counts above 3,000 are approximate). "No type" is part of Other and never one of the four.
- **Colours** belong to a type while the app runs: a refresh that changes the ranking doesn't recolour a type that stays. New brushes in `Theme.axaml`, checked for colour blindness in both themes:

  | | 1 | 2 | 3 | 4 | Other |
  |---|---|---|---|---|---|
  | Light | `#2F55C8` | `#F47230` | `#00B894` | `#F2A600` | `#A9B2BF` |
  | Dark | `#5B7BE8` | `#E76624` | `#00A888` | `#D28E05` | `#6E7887` |

- **Look:** a thin gap in the card's colour between segments, at most four horizontal lines, dates under every second column, legend below. Text uses the text brushes, never a series colour.
- **Tooltip:** "Week of 31 Aug 2026", each type with its count, and the total. The current week adds "so far".
- **Click:** a type's segment opens Search with that type and Monday to Sunday. "Other" opens the week alone.
- **Little history:** when only the last 4 weeks have documents, show the last 28 days as plain daily totals (one more facets call, a click opens the day). Without any documents: "No documents yet" and the Upload button.
- **Motion:** the columns grow once, the first time Home shows them in a session; never on a refresh or theme change. A switch on the control turns it off for tests and live checks. The app's other charts stay still.
- **Accessibility:** the chart's accessible name sums it up, as `UploadHistogramBar.Describe` does for the search histogram. The figures and rows are buttons that the keyboard reaches.

### Build

- **Client:** `AppArea.Home`, `IsHomeShown` and `ShowHomeCommand` in `MainWindowViewModel`. New `HomeViewModel` with small view models per part. The chart's data comes from a pure `WeeklyTypeChart` that takes the totals, the type counts and the per-type buckets, so the maths is tested without a UI. Time comes from `TimeProvider`.
- **Opening a filtered search** goes through one new method on `MainWindowViewModel` that clears the query and filters, sets the new ones once and runs one search. Use `SearchFiltersViewModel.SetUploadedRange` and its options; don't build a second way to filter.
- **Desktop:** `Views/Home/HomeView.axaml` and `Views/Home/WeeklyTypeChartView.axaml`. Copy how `UploadHistogram` draws, follows the theme and reports clicks. Reuse `ResultThumbnailLoader` for the thumbnails. Below about 1,100 pixels the lower row stacks, and the page scrolls.
- **Planned parts:** enable `RailHome` and remove `PlannedFeatures.Home`, its `PlannedCheck` line and its row in `MainWindowTests`. Home shows no planned parts of its own.

### Done when (slice 2)

- Client tests: `WeeklyTypeChart` (top four, ties, Other, never negative, no types, 26 weeks across a year's end, little history, this week), `HomeViewModel` (each part failing alone, the cache, reload after an upload, sign-out while loading, no routed tags, at most 4 calls at once), and the filters each click sets.
- Desktop tests: the rail opens Home, a figure and a chart segment open the right search, both themes, a narrow window. Screenshots looked at.
- New live check `home`, registered in `Program.Checks`: uploads a document, sees the figures and Recently added follow, opens it from Home, clicks this week's column and finds the document in the results.
- Looked at once with the data from slice 1, in both themes, beside the two pictures.
- `docs/ARCHITECTURE.md` names Home and decision 4. "Copy these files" in AGENTS.md needs no change.

### Watch out (slice 2)

- LiveCharts draws a moment after the layout. A headless screenshot taken at once shows an empty chart (seen while making the mock): run the dispatcher and the render timer a few times first.
- The preview's page is a native web view. Hide the dock while Home shows, as for Processing, or it paints over Home.
- Counts of failed and running uploads cover what the person may see: an administrator gets everyone's.

## Out of scope

Saved searches, recently opened, tasks, adding or arranging widgets, Home as the start screen, new API endpoints, an upload date in the API, the web client, the top bar.

## Decided during build

- **One Definition of done run for both slices,** at the end (the user, 2026-12-25), instead of one per slice.
- **The dev stack was reset** (`down.ps1 -Volumes`, `up.ps1`) with the user's OK, then loaded with the default sample set.
- **A bundle's own `CreatedAt` keeps the real date.** The seeder moves only what this spec lists: sheets, job and events.
- **Moving dates is safe to repeat.** Each target date is absolute, so a run stopped halfway writes the same dates again.
- **Home reloads twice after an upload:** a second after it finishes, and again once it is searchable, because the index learns about it a little later than the job does. An upload the server just accepted refreshes only Your uploads.
- **"This week" is the whole week,** Monday to Sunday, in the figure's search and in "by you".
- **The daily chart has no legend** and one colour. An empty chart offers Upload only when the person can see no document at all; otherwise it says that nothing was added in the last 26 weeks.
- **A figure that couldn't be loaded** shows a dash and "Couldn't load. Try again"; its click tries again instead of opening a search.
- **The tooltip and the legend are ordinary controls,** not LiveCharts' own, so their text uses the text brushes and the tooltip can show the total. The chart works out which segment is under the mouse from its scale.
- **The lower row stacks when the page, without the rail, is narrower than 1,100 px.** The window can't be narrower than 1,100 px, so measuring the window would never have stacked it.
- **An upload's row** opens its document when it is ready, otherwise Processing at Mine, which says more.
- **Two live checks tripped over the seeded labels** and were fixed: a picker entry can be below the visible part (`LiveSession.ClickInPopup` now scrolls to it), and `facets` first closes a list that an earlier check left open.