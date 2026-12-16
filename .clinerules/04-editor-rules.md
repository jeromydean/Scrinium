## Editor & Loop Guardrails
- **Exact `old_text` Match:** `old_text` must match the file content verbatim, including whitespace and indentation.
- **Strip Line Prefixes:** Never include the `  12 | ` line-number prefix from `read_files` in `old_text`. Only copy text after `| `.
- **BOM Awareness:** Account for a Byte Order Mark (BOM) if editing the very first line of a file.
- **Small Edits:** Make small, incremental edits rather than huge block replacements.
- **Quotes & Backslashes:** When `old_text` or `new_text` contains nested quotes (`\"`, `\'`), regex, or backslashes (`\\`), include 3–5 surrounding lines of unmodified context to anchor the match. If the `editor` tool fails once due to escaping mismatches, do not retry `editor`—immediately fall back to rewriting the file or running a quick `node`/`python` replacement command via terminal.
- **2-Strike Stop Rule:** For all other edit failures, if an `editor` call fails twice on the same file, STOP retrying and ask the user for help with `ask_followup_question`.
