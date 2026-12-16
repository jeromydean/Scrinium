# Task template

Copy this into your prompt when you give an AI agent (e.g. Cline + Gemma) a task. The **Done when** line matters most: it tells the agent exactly where to stop. Keep each task to one feature or fix, about 5 files.

```markdown
**Goal:** <one sentence: what should be true after this task>

**Done when:**
- <observable, testable result, e.g. "UploadValidator rejects files over 50 MB with error X; test covers it">
- Definition of done in AGENTS.md passes (format, build, test, verify format).

**Files:** <files/folders to change; "copy X" if there is an example in AGENTS.md "Copy these files">

**Out of scope:** <what NOT to touch, e.g. "don't change the Solr schema", "no new packages">

**PLAN item:** <roadmap line in PLAN.md this belongs to, or "new">
```

## Example

```markdown
**Goal:** Sheets can be promoted to bundles.

**Done when:**
- `Document.Promote()` clears `BundleId`, keeps `OriginalBundleId`, and throws `InvalidOperationException` if the document is already a bundle.
- Tests cover promote (normal), promote of a bundle (error), and that `OriginalBundleId` is unchanged.
- Definition of done in AGENTS.md passes.

**Files:** `src/Scrinium.Core/Models/`, `tests/Scrinium.Core.Tests/`. Copy the test style of `UploadValidatorTests.cs`.

**Out of scope:** repositories, EF mapping, endpoints, Solr (separate tasks).

**PLAN item:** Roadmap §1 "Single document table".
```

## Tips

- One task per conversation. Long tasks lose early context; the agent writes a handoff into PLAN.md "Current focus" and you start a new task.
- Name the example file to copy. Small models imitate code much better than they follow prose.
- Say what's out of scope. Otherwise "helpful" extra changes appear.
- If the task needs a package that isn't pre-approved (AGENTS.md "Ask first"), say in the prompt whether it's approved.
