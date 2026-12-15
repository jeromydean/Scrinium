## Editor & Loop Guardrails
- **Exact `old_text` Match:** `old_text` must match the file content verbatim, including whitespace and indentation.
- **Strip Line Prefixes:** Never include the `  12 | ` line-number prefix from `read_files` in `old_text`. Only copy text after `| `.
- **BOM Awareness:** Account for a Byte Order Mark (BOM) if editing the very first line of a file.
- **Small Edits:** Make small, incremental edits rather than huge block replacements.
- **2-Strike Stop Rule:** If an `editor` call fails twice on the same file, STOP retrying and ask the user for help with `ask_followup_question`.