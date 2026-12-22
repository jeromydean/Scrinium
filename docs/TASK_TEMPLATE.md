# Task template

Roadmap items in PLAN.md have IDs. The normal way to start a task is just **`implement <ID>`** (e.g. `implement DOC-1`):

- If `docs/tasks/<ID>.md` exists, the agent follows it.
- If not, the agent writes it from this template and stops so you can review it. Then say `implement <ID>` again.

You can also paste this template straight into a prompt for one-off work. The **Done when** line matters most: it tells the agent exactly where to stop. Keep each task to one feature or fix, about 5 files.

Specs live in `docs/tasks/<ID>.md`. Start each with `# <ID>: <title>` and a `**PLAN item:** ... **Status:** draft | ready` line, and add `**Decisions already made (don't revisit):**` for choices the agent shouldn't reopen.

```markdown
**Goal:** <one sentence: what should be true after this task>

**Done when:**
- <observable, testable result, e.g. "UploadValidator rejects files over 50 MB with error X; test covers it">
- Definition of done in AGENTS.md passes (format, build, test, verify format).

**Files:** <files/folders to change; "copy X" if there is an example in AGENTS.md "Copy these files">

**Out of scope:** <what NOT to touch, e.g. "don't change the OpenSearch mapping", "no new packages">

**PLAN item:** <roadmap line in PLAN.md this belongs to, or "new">
```

## Example

```markdown
**Goal:** A sheet can be placed between two other sheets of its bundle without moving either.

**Done when:**
- `SheetPositions.Between(long before, long after)` returns a position strictly between the two, throws `ArgumentOutOfRangeException` when `before` is below 1 or not below `after`, and throws `InvalidOperationException` when there is no gap left.
- Tests cover a wide gap (normal), adjacent positions (error), and `before` = 0 (error).
- Definition of done in AGENTS.md passes.

**Files:** `src/Scrinium.Core/Models/`, `tests/Scrinium.Core.Tests/`. Copy the test style of `UploadValidatorTests.cs`.

**Out of scope:** repositories, EF mapping, endpoints, OpenSearch (separate tasks).

**PLAN item:** new.
```

## Tips

- One task per conversation. Long tasks lose early context; the agent writes a handoff into PLAN.md "Current focus" and you start a new task.
- Name the example file to copy. Small models imitate code much better than they follow prose.
- Say what's out of scope. Otherwise "helpful" extra changes appear.
- If the item has planned parts in the desktop app (UI-28: entries in `src/Scrinium.Client/Planned/PlannedFeatures.cs` naming its ID), say in **Done when** that its controls are enabled and its catalog entries removed. `docker/ui-live-check.ps1` fails while an entry names an item that is no longer open in PLAN.md.
- If the task needs a package that isn't pre-approved (AGENTS.md "Ask first"), say in the prompt whether it's approved.
