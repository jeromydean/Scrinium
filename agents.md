AI Coding Agent Guidelines (.NET / C#)


1. Project Overview & .NET Commands

• Tech Stack: .NET / C# (check .csproj / Directory.Build.props for target framework and nullable/implicit-usings settings).
• Build (Fast / Low Output): dotnet build --no-restore --verbosity minimal (use dotnet build --verbosity minimal only if NuGet packages changed).
• Test (Single Class / Filter): dotnet test --no-build --filter "FullyQualifiedName~YourTestClassName" --verbosity minimal
• Format: dotnet format --verify-no-changes (or dotnet format to auto-apply .editorconfig rules).

2. Task & PLAN.md Tracking

• Check PLAN.md first: At the start of a task, read PLAN.md in the repository root to understand pending items and current priorities.
• Update upon completion: After completing a task or milestone—and only after dotnet build (and relevant tests) pass—update PLAN.md to mark the item complete (e.g., - [x]) or move it to a completed section, preserving the file's existing format.
• Scope & discoveries: Do not mark partially finished work as done. If you uncover necessary follow-up tasks or blockers during implementation, add them concisely to PLAN.md rather than silently skipping them.

3. Code Formatting & .editorconfig

• Before editing or creating any .cs, .csproj, or config files, read .editorconfig (in the workspace or repository root) if you have not already read it in this session.
• Strictly obey .editorconfig rules—especially indent_style, indent_size, end_of_line (crlf vs. lf), file-scoped vs. block-scoped namespaces, var preferences, and using directive placement.

4. Context Protection & File Reading

• Never read build artifacts (bin/, obj/), IDE folders (.vs/), test result dumps (TestResults/), lockfiles (packages.lock.json), or minified web assets (wwwroot/lib/).
• Read the .csproj file first when working in a new project to check TargetFramework, <Nullable>, <ImplicitUsings>, and installed NuGet packages before writing code.
• For large .cs files (300+ lines), search for the specific class or method first and read targeted line ranges instead of loading the entire file.
• If an editor call fails due to "text not found" when attempting a full-file rewrite, do NOT retry the same text. Instead, write the new content to a temporary file (e.g., `filename.ext.new`) and use a PowerShell command (`Move-Item -Force`) to overwrite the original file.

5. File Editing & Loop Prevention

• Read before editing: Always read the target file immediately before editing to confirm exact indentation and line endings.
• Surgical edits (editor / replace_in_file): Include at least 3 unchanged context lines above and below your change so old_text is unique and matches character-for-character.
• Full rewrites: Do not pass partial snippets to editor (which duplicates code). Either provide the entire file as old_text or use write_to_file.
• No retry loops: If an edit fails once, NEVER retry the exact same old_text. Re-read the file to check CRLF/LF line endings and indentation, break the edit into smaller unique blocks, or overwrite the whole file cleanly.

6. Windows / PowerShell Rules

• Do not use echo or shell redirection to write C# files; use the file editing tools (editor / write_to_file).
• Prefer Cline's built-in search and file tools over Unix shell commands (grep, sed, awk, rm -rf).
• Avoid && command chaining in PowerShell; run sequential commands separately or with ;.

7. Verification

• After editing .cs files, read the modified section back to verify there are no duplicated blocks or missing braces, run dotnet build --no-restore --verbosity minimal (and targeted dotnet test if tests exist), and update PLAN.md before finishing.