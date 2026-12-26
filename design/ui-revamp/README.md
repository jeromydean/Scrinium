# UI revamp concept

Static mock-ups for a desktop UI geared to enterprise search. They are drawn with real Avalonia XAML
(`design/Scrinium.Desktop.Concept`, not in `Scrinium.slnx`) and synthetic data, and rendered headless.
Regenerate with `.\design\render-concept.ps1`.

Purple tags (e.g. `ING-2`, `SEC-5`) mark placeholders for roadmap items in `PLAN.md`; `idea` marks
proposals not on the roadmap yet.

| File | Shows |
|---|---|
| `01-home-*` | Dashboard: key figures, saved searches as widgets, tasks (LATER-2), uploads, recent documents |
| `ui-23a-home-*` | Home as UI-23a builds it (2026-12-25), with a real LiveCharts chart. Made outside the concept project, so the render script does not regenerate it |
| `02-search-*` | Facets with counts (SEARCH-4), filter chips, bulk actions, hit snippets, preview with hit navigation |
| `03-document-tabs-*` | Several documents open as tabs; viewer with find, page strip with hit counts; inspector (UI-14) |
| `04-side-by-side-light` | Two documents docked side by side, linked scrolling |
| `05-docking-drag-light` | Dragging a tab: docking guide and drop preview |
| `06-processing-light` | Upload pipeline per file, failures with reasons, upload defaults |
| `07-settings-users-groups-light` | Settings: groups from the identity provider, permission levels (SEC-1), tag delegation (D7) |
| `08-settings-tags-light` | Tags with access rules (SEC-5), automatic assignment, retention (RET-1) |
