AI Coding Agent Guidelines (.NET / C# — Cline v4.1+)


1. Project Overview & .NET Commands

• Tech Stack: .NET / C# (check .csproj / Directory.Build.props for target framework and nullable/implicit-usings settings).
• Build (Fast / Low Output): dotnet build --no-restore --verbosity minimal (use dotnet build --verbosity minimal only if NuGet packages changed).
• Test (Single Class / Filter): dotnet test --no-build --filter "FullyQualifiedName~YourTestClassName" --verbosity minimal
• Format: dotnet format --verify-no-changes (or dotnet format to auto-apply .editorconfig rules).

2. Task & PLAN.md Tracking

• Check PLAN.md first: At the start of a task, use read_files on PLAN.md in the repository root to understand pending items and current priorities.
• Update upon completion: After completing a task or milestone—and only after dotnet build (and relevant tests) pass—update PLAN.md with editor to mark the item complete (e.g., - [x]) or move it to a completed section, preserving the file's existing format.
• Scope & discoveries: Do not mark partially finished work as done. If you uncover necessary follow-up tasks or blockers during implementation, add them concisely to PLAN.md rather than silently skipping them.

3. Code Formatting & .editorconfig

• Before editing or creating any .cs, .csproj, or config files, read .editorconfig (in the workspace or repository root) via read_files if you have not already read it in this session.
• Strictly obey .editorconfig rules—especially indent_style, indent_size, end_of_line (crlf vs. lf), file-scoped vs. block-scoped namespaces, var preferences, and using directive placement.

4. Context Protection & File Reading

• Never read build artifacts (bin/, obj/), IDE folders (.vs/), test result dumps (TestResults/), lockfiles (packages.lock.json), or minified web assets (wwwroot/lib/).
• Read the .csproj file first via read_files when working in a new project to check TargetFramework, <Nullable>, <ImplicitUsings>, and installed NuGet packages before writing code.
• For large .cs files (300+ lines), use search_codebase first and read targeted line ranges with read_files instead of loading the entire file.

5. File Editing & Loop Prevention (Cline v4 editor Tool)

• Use only your built-in Cline v4 tools: read_files, search_codebase, editor, and run_commands. Do not look for legacy tools like write_to_file or replace_in_file.
• Always prefer small, surgical editor edits (10–30 lines): Never pass an entire large file as old_text unless the file is tiny (<30 lines)—large old_text blocks frequently fail with "text not found" due to Windows CRLF (\r\n) vs. LF (\n) line-ending or UTF-8 BOM mismatches. Include 3–5 unique, unchanged context lines above and below your target change.
• If editor fails with "text not found" once, NEVER retry the exact same old_text:
	1. First, try a smaller, unique 5–10 line old_text anchor block around the exact method or property you want to change.
	2. If editor still fails (or when creating a brand-new file / doing a full-file replacement), use run_commands with PowerShell Base64 decoding so quotes, braces, and $ characters are never mangled:
powershell -NoProfile -Command "[IO.File]::WriteAllText('path/to/File.cs', [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('BASE64_STRING')))"

6. Windows / PowerShell Rules

• Never use echo, cat << EOF, or raw string redirection in PowerShell to write C# files, as $ interpolation, quotes, and {} braces will corrupt the code.
• Prefer read_files and search_codebase over Unix shell commands (grep, sed, awk, rm -rf).
• Avoid && command chaining in PowerShell; run sequential commands separately or with ;.

7. Verification

• After editing .cs files, read the modified section back with read_files to verify there are no duplicated blocks or missing braces, run dotnet build --no-restore --verbosity minimal (and targeted dotnet test if tests exist), and update PLAN.md before finishing.