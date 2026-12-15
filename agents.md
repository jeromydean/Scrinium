AI Coding Agent Guidelines


1. Code Formatting (.editorconfig)

• Before editing or creating any code files, read .editorconfig (in the workspace or repository root) if you have not already read it in this session.
• Strictly match its indent_style (tabs vs. spaces), indent_size, end_of_line (lf vs. crlf), trim_trailing_whitespace, and insert_final_newline settings on every change.

2. File Editing & Loop Prevention

To avoid getting stuck in tool loops or mangling files during edits, follow these rules strictly:

Surgical Edits vs. Full Rewrites

• Surgical edits (editor / replace_in_file): Include at least 3 unchanged context lines above and below your change so old_text is unique and matches existing indentation and line endings character-for-character.
• Large refactors or full rewrites: Do not pass partial snippets to editor (which causes duplicated/mangled code). Either provide the entire current file content as old_text, or use the full-file write tool (write_to_file) directly.

Handling Failed Edits (No Loops)

• Always read the target file (read_file / read_files) before editing to confirm exact whitespace and line endings.
• If an editor call fails once, NEVER retry the exact same old_text. Re-read the file to check line endings/indentation, break the edit into smaller unique blocks, or overwrite the whole file cleanly.
• Avoid using echo or raw shell redirection in terminal commands to write code files, as PowerShell/shell quoting will corrupt special characters.

3. Verification

• After modifying a file, read it back (read_file / read_files) to verify there is no duplicated code, missing lines, or .editorconfig violations before moving to the next step.