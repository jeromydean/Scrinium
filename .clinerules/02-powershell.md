# Shell: PowerShell 7 (pwsh) on Windows

`run_commands` runs every command in **PowerShell 7** from the workspace root. Write PowerShell, not bash or cmd.

## Bash habits to avoid

| Don't | Do |
|---|---|
| `ls -la`, `find . -name x` | `git ls-files -co --exclude-standard`, or `Get-ChildItem -Recurse -Filter x -Name` |
| `cat file`, `head`, `tail` | `read_files` (with `start_line`/`end_line`) |
| `grep -r pattern .` | `search_codebase`; inside a pipeline, `Select-String 'pattern'` |
| `echo x > file`, `cat <<EOF`, `touch` | `editor`. Never create or change files from the shell. |
| `rm -rf dir` | `Remove-Item -LiteralPath 'dir' -Recurse -Force -WhatIf` first, then without `-WhatIf` (ask first, see AGENTS.md) |
| `mkdir -p a/b` | `New-Item -ItemType Directory -Force 'a/b'` (or let `editor` create the file) |
| `export X=1` | `$env:X = '1'` |
| `which dotnet` | `Get-Command dotnet` |
| `cmd /c ...`, `pwsh -Command ...` | Write the command directly; it is already running in pwsh. |

## Quoting

- Escape with a backtick (`` ` ``), not a backslash. Inside double quotes, `\"` ends the string.
- Use single quotes for literal paths and patterns: `'src/My App/Foo.cs'`.
- Sequence dependent commands with `;` or `&&`, or better, use separate `run_commands` calls.

## Rules

- **One line per command.** No multi-line strings, no here-strings (`@" ... "@`), and no unclosed quotes. They leave the terminal waiting at a `>>` prompt and the command never finishes. Put long text in a file with `editor`.
- Never use `cmd /c`, `rmdir /s`, `rd /s`, `del /s`, or a delete aimed outside the repo. A hook blocks them; they're how a mis-quoted path deletes a whole drive.
- Cline runs commands with `$ErrorActionPreference = 'Stop'`, so the first failing PowerShell cmdlet stops the command.
- Native programs (`dotnet`, `git`): exit code is in `$LASTEXITCODE`; 0 means success.
- No interactive or endless commands: no `dotnet watch`, no `dotnet run` for servers, nothing that prompts. Add non-interactive flags (`--yes`, `--force`) when a command might ask.
- Git: always `git --no-pager ...`, e.g. `git --no-pager diff --stat`, `git --no-pager log -n 10 --oneline`.
- dotnet: always pass `--nologo -v q --tl:off` to `build` and `test`. That keeps output to errors, warnings and the summary.
- Filter big output: `| Select-Object -First 40`, or `| Select-String 'error|FAIL'`.
- If a command is still running after 5 minutes, Cline detaches it and returns a log-file path. Read that log with `read_files` instead of re-running the command.
