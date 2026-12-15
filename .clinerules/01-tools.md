# Cline tools (v4.1.28)

Project facts, commands, and boundaries are in `AGENTS.md`, already in your context. Don't re-read it.

## Your tools, exactly

Act mode: `read_files`, `search_codebase`, `run_commands`, `editor`, `ask_question`, `fetch_web_content`, `skills`.
Plan mode: the same minus `editor` (you cannot edit files in Plan mode).

These do **not** exist; never call them: `read_file`, `write_to_file`, `replace_in_file`, `execute_command`, `list_files`, `list_code_definition_names`, `search_files`, `attempt_completion`, `ask_followup_question`, `plan_mode_respond`, `new_task`, `browser_action`, `apply_patch`, `submit_and_exit`.

## How to use each one

**Paths are absolute.** `read_files` and `editor` need full paths, e.g. `c:\src\gemma\src\Foo\Bar.cs`. Build them from the workspace root shown in your environment details.

| Need | Call |
|---|---|
| List files | `run_commands` with `git ls-files -co --exclude-standard` (skips `bin/`, `obj/`). Filter it: `git ls-files -co --exclude-standard src/Foo` or `... \| Select-String '\.csproj$'`. There is no list tool. |
| Find code | `search_codebase` with `{"queries": ["<regex>", ...]}`. There is no file-type filter, so make the regex specific: `class\s+OrderService\b`, `interface\s+IClock\b`, `PackageReference.*Include="xunit`. Several independent queries can go in one call. |
| Read files | `read_files` with `{"files": [{"path": "<abs>"}, {"path": "<abs>", "start_line": 120, "end_line": 220}]}`. Read several known files in one call. Use a line range when you only need part of a file. |
| Create a file | `editor` with `path` and `new_text`, and **no** `old_text`. |
| Change a file | `editor` with `path`, `old_text`, `new_text`. See the rules below. |
| Insert lines | `editor` with `path`, `new_text`, `insert_line` (inserted before that line; use line count + 1 to append). |
| Build / test / format / git | `run_commands` with `{"commands": ["dotnet build --nologo -v q --tl:off"]}`. See `02-powershell.md`. |
| Blocked on a decision | `ask_question` with one `question` and 2–5 `options`. Don't ask what a tool can tell you. |

Don't use `fetch_web_content` or `skills` unless the user asks. No MCP servers are configured.

## `editor` rules

- `old_text` must match the file **exactly once**: same whitespace, indentation and comments. Copy it from the latest `read_files` output, never from memory.
- `read_files` shows every line as `  12 | code`. The `12 | ` prefix is **not** in the file: copy only what comes after `| `, keeping its indentation exactly.
- Keep `old_text` short: 3–10 lines, just enough to be unique. Keep each call under ~6000 characters; split big changes into several calls.
- **One `editor` call per file per response.** Parallel calls on the same file can silently lose an edit (a known Cline bug). Edits to *different* files can go in the same response.
- If an edit fails ("not found" or "multiple matches"), `read_files` that region again, then retry with corrected or longer `old_text`.
- Edits are never auto-retried. Read the result of each call.

## Calling tools

- Call tools only through the tool interface. **Never write a tool call as JSON or code in your reply text.** Cline can't run it, and your turn ends with nothing done.
- Batch only **independent** work in one response: several files in one `read_files`, several regexes in one `search_codebase`.
- Never put dependent steps in one call. Commands in one `run_commands` call can run concurrently, so `build` and then `test` must be two separate calls.
- Tool output is capped at ~48k characters and the middle is cut out. Narrow regexes and filtered commands beat broad ones.

## Finishing

There is no completion tool. When the Definition of done in `AGENTS.md` is met, end your turn with a short plain-text reply: what changed (file paths), and the build and test results you actually saw. If something isn't done, say what and why.

Never commit. Leave changes uncommitted for the user.

## Approval

Your commands are auto-approved: the user does **not** see them before they run. For anything on the **Ask first** list in `AGENTS.md`, call `ask_question` first and wait for a yes.

A hook (`.clinerules/hooks/PreToolUse.ps1`) **stops the whole task** if you try:
- anything that creates a commit, or an irreversible git operation (the **Never** list in AGENTS.md)
- an `editor` write outside the repo, inside `.git/`, or to `.clinerules/hooks/`

A second hook (`PostToolUse.ps1`) watches for loops. After a failed edit it adds a "Loop guard" or "Edit failed" note telling you what to fix: follow it. It stops the task after 4 failed edits in a row on one file, or 3 identical calls in a row.

Don't try to work around either hook.

## When something fails

- Never repeat an identical call that just failed.
- After 2 failures on the same step, re-read the file or the error and change approach.
- After 3 failures, use `ask_question` and say what you tried.
- Compiler errors give file, line and code (e.g. `CS8618`). Fix the first error first; later ones often follow from it.
