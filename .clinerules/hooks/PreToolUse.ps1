# Cline PreToolUse hook (Windows). Cline 4.1.28 runs this before every tool call:
#   powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File PreToolUse.ps1
# Input on stdin:  { taskId, workspaceRoots: [..], preToolUse: { toolName, parameters: { <name>: <string> } } }
# Output on stdout: { cancel, errorMessage? }   "cancel: true" stops the task and shows errorMessage.
#
# Why this exists: in Cline 4.1.28 the "Execute commands" auto-approve toggle approves EVERY
# run_commands call; nothing classifies commands as safe or unsafe. This hook is the hard stop for
# the AGENTS.md "Never" list:
#   run_commands: anything that creates a git commit (commit, merge, pull, rebase, cherry-pick, revert,
#                 am, any --continue) and irreversible git operations (push, reset --hard, clean -f,
#                 stash drop/clear, branch -D). The abort forms (--abort/--quit/--skip) are allowed.
#   run_commands: also `cmd /c`, cmd-style recursive deletes (rmdir/rd/del /s), `format X:`, and
#                 PowerShell deletes (Remove-Item, rm, del, ...) aimed outside the workspace, at the
#                 workspace root, at ~ or at an unresolvable $variable path.
#   editor:       writes outside the workspace, inside .git, or to .clinerules/hooks (this guard).
#   editor:       new_text that suppresses analyzers (#pragma warning disable, SuppressMessage, NoWarn).
#   run_commands: `dotnet add ... package <Id>` for packages not pre-approved in AGENTS.md.
#   run_commands: file writes from the shell (Set-Content, Add-Content, Out-File, New-Item -Value,
#                 python/node one-liners, `>` redirection to a file). Files are changed with `editor`.
# It is a backstop, not a sandbox: a deliberately disguised command can get past it, and if this
# script itself fails, Cline lets the tool call through.
# Must stay compatible with Windows PowerShell 5.1 and PowerShell 7.

$ErrorActionPreference = 'Stop'

function Write-HookResult([bool]$Cancel, [string]$Message) {
    $result = @{ cancel = $Cancel }
    if ($Message) { $result.errorMessage = $Message }
    [Console]::Out.Write(($result | ConvertTo-Json -Compress))
    exit 0
}

function Stop-Tool([string]$Reason) {
    Write-HookResult $true ("Blocked by .clinerules/hooks/PreToolUse.ps1: $Reason " +
        "Per AGENTS.md the user does this, not the agent. Leave it for the user and report what you did.")
}

try {
    $hookInput = [Console]::In.ReadToEnd() | ConvertFrom-Json
} catch {
    Write-HookResult $false ''
}

$tool = [string]$hookInput.preToolUse.toolName
$params = $hookInput.preToolUse.parameters

# ---------------------------------------------------------------- editor: path guard
if ($tool -in @('editor', 'write_to_file', 'replace_in_file', 'apply_patch')) {
    $roots = @(@($hookInput.workspaceRoots) + @($hookInput.workspace_roots) | Where-Object { $_ })
    $path = [string]$params.path
    if (-not $path -or $roots.Count -eq 0) { Write-HookResult $false '' }

    try { $full = [System.IO.Path]::GetFullPath($path) } catch { Write-HookResult $false '' }

    $inside = $null
    foreach ($root in $roots) {
        $r = [System.IO.Path]::GetFullPath([string]$root).TrimEnd('\', '/') + '\'
        if ($full.StartsWith($r, [System.StringComparison]::OrdinalIgnoreCase)) { $inside = $r; break }
    }
    if (-not $inside) { Stop-Tool "editing '$path' is outside the workspace." }

    $relative = $full.Substring($inside.Length).Replace('/', '\')
    if ($relative -match '^(?i)\.git(\\|$)') { Stop-Tool "editing files inside .git is not allowed." }
    if ($relative -match '^(?i)\.clinerules\\hooks(\\|$)') { Stop-Tool "editing Cline hooks is not allowed." }

    # Analyzer suppressions: AGENTS.md says fix the code instead.
    $newText = [string]$params.new_text
    if ($newText -match '(?i)#pragma\s+warning\s+disable|\bSuppressMessage\b|<NoWarn>') {
        Write-HookResult $true ("Blocked by .clinerules/hooks/PreToolUse.ps1: the edit to '$path' suppresses an analyzer " +
            "(#pragma warning disable, SuppressMessage or NoWarn). AGENTS.md forbids this: fix the code using the " +
            "'Common build errors' table, or ask the user.")
    }

    Write-HookResult $false ''
}

if ($tool -notin @('run_commands', 'execute_command')) {
    Write-HookResult $false ''
}

# ---------------------------------------------------------------- run_commands: git guard
# Parameters arrive as strings; "commands" is a JSON-encoded array. Scan every value.
$values = foreach ($p in @($params.PSObject.Properties)) {
    $v = [string]$p.Value
    $decoded = $null
    if ($v.TrimStart().StartsWith('[')) { try { $decoded = @($v | ConvertFrom-Json) } catch { $decoded = $null } }
    if ($null -ne $decoded) {
        foreach ($item in $decoded) {
            if ($item -is [string]) { $item }
            elseif ($null -ne $item.command) { (@([string]$item.command) + @($item.args | ForEach-Object { [string]$_ })) -join ' ' }
            else { [string]$item }
        }
    } else { $v -replace '\\"', '"' }
}
$text = @($values) -join "`n"

# Split into individual commands, then find the git subcommand in each one.
# Skips global options such as -C <path>, -c <key=value>, --no-pager.
$gitPattern = '(?i)(^|[\s"''&(])git(\.exe)?["'']?((\s+-[cC]\s+\S+)|(\s+--?[A-Za-z][\w-]*(=\S+)?))*\s+(?<sub>[a-z][\w-]*)(?<rest>.*)$'
$commitSubcommands = @('commit', 'merge', 'pull', 'rebase', 'cherry-pick', 'revert', 'am')

$roots = @(@($hookInput.workspaceRoots) + @($hookInput.workspace_roots) | Where-Object { $_ } |
    ForEach-Object { [System.IO.Path]::GetFullPath([string]$_).TrimEnd('\', '/') })
$deleteCommands = @('remove-item', 'ri', 'rm', 'rmdir', 'rd', 'del', 'erase')

# Keep in sync with "Ask first" in AGENTS.md.
$approvedProductionPackages = @('Microsoft.Extensions.Logging.Abstractions', 'Microsoft.Extensions.DependencyInjection.Abstractions',
    'Microsoft.Extensions.Options', 'Microsoft.Extensions.Http')
$approvedTestPackages = @('Moq', 'Microsoft.Extensions.TimeProvider.Testing')

# Returns $true when a delete target is outside the workspace, is the workspace root, or can't be resolved.
function Test-UnsafeDeleteTarget([string]$Token) {
    $t = $Token.Trim().Trim("'", '"')
    if (-not $t) { return $false }
    if ($t -match '^\$' -or $t -match '^~' -or $t -match '(?i)\$env:') { return $true }
    if ($roots.Count -eq 0) { return $false }
    $probe = $t -replace '[*?]', 'x'
    try {
        if ([System.IO.Path]::IsPathRooted($probe)) { $full = [System.IO.Path]::GetFullPath($probe) }
        else { $full = [System.IO.Path]::GetFullPath((Join-Path $roots[0] $probe)) }
    } catch { return $true }
    $full = $full.TrimEnd('\', '/')
    foreach ($r in $roots) {
        if ($full.Equals($r, [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
        if ($full.StartsWith($r + '\', [System.StringComparison]::OrdinalIgnoreCase)) { return $false }
    }
    return $true
}

foreach ($segment in ($text -split '[;\n|]|&&|\|\|')) {
    # ---- dangerous shell patterns (the cmd.exe quoting bug that can delete a drive root)
    if ($segment -match '(?i)(^|[\s&(''"])cmd(\.exe)?["'']?\s+/[ck]\b') { Stop-Tool "'cmd /c' is not allowed; write the PowerShell command directly." }
    if ($segment -match '(?i)(^|[\s&(''"])(rmdir|rd|del|erase)(\.exe)?\s+(/[a-z]\s+)*/s\b') { Stop-Tool "recursive cmd-style deletes (/s) are not allowed." }
    if ($segment -match '(?i)(^|[\s&(''"])format(\.com)?\s+[a-z]:') { Stop-Tool "'format' is not allowed." }

    # ---- PowerShell deletes must stay inside the workspace
    $tokens = @([regex]::Matches($segment, "'[^']*'|`"[^`"]*`"|\S+") | ForEach-Object { $_.Value })
    $start = 0
    while ($start -lt $tokens.Count -and $tokens[$start] -in @('&', '.')) { $start++ }
    if ($start -lt $tokens.Count -and ($deleteCommands -contains $tokens[$start].Trim("'", '"').ToLowerInvariant())) {
        for ($k = $start + 1; $k -lt $tokens.Count; $k++) {
            $tok = $tokens[$k]
            if ($tok -match '^-[A-Za-z]+:(.+)$') { $tok = $Matches[1] }
            elseif ($tok -match '^-') { continue }
            if (Test-UnsafeDeleteTarget $tok) { Stop-Tool "deleting '$tok' is outside the workspace (or can't be checked)." }
        }
    }

    # ---- NuGet packages: only the AGENTS.md pre-approved list
    $pkg = [regex]::Match($segment, '(?i)\bdotnet(\.exe)?\s+add\s+(?<proj>(?!package\b)\S+\s+)?package\s+(?<id>[A-Za-z0-9_.-]+)')
    if ($pkg.Success) {
        $id = $pkg.Groups['id'].Value
        $proj = $pkg.Groups['proj'].Value.Trim().Trim("'", '"')
        $isTestProject = $proj -match '(?i)\.Tests\b'
        $allowed = if ($isTestProject) { $approvedTestPackages } else { $approvedProductionPackages }
        if (-not ($allowed | Where-Object { $_ -ieq $id })) {
            $kind = if ($isTestProject) { 'test' } else { 'production' }
            Write-HookResult $true ("Blocked by .clinerules/hooks/PreToolUse.ps1: package '$id' is not pre-approved for " +
                "$kind projects in AGENTS.md. Use ask_question to get the user's approval first.")
        }
    }

    # ---- File writes from the shell: use the editor tool instead
    $writesFile = ($segment -match '(?i)(^|[\s&(])(Set-Content|Add-Content|Out-File)\b') -or
        ($segment -match '(?i)(^|[\s&(])New-Item\b.*\s-Value\b') -or
        ($segment -match '(?i)(^|[\s&(])(python3?|py|node)(\.exe)?\s+(-c|-e|--eval)\b') -or
        ($segment -match '(^|[^\d>-])>{1,2}\s*(?!\$null\b|&|NUL\b)["'']?[\w.\\/:-]')
    if ($writesFile) {
        Write-HookResult $true ("Blocked by .clinerules/hooks/PreToolUse.ps1: writing files from the shell bypasses the " +
            "editor safety checks. Create or change files with the editor tool.")
    }

    $m = [regex]::Match($segment, $gitPattern)
    if (-not $m.Success) { continue }

    $sub = $m.Groups['sub'].Value.ToLowerInvariant()
    $rest = ' ' + $m.Groups['rest'].Value + ' '

    $isAbort = $rest -match '\s--(abort|quit|skip)\b'
    if ($rest -match '\s--continue\b' -or (($commitSubcommands -contains $sub) -and -not $isAbort)) {
        Stop-Tool "'git $sub' creates a commit."
    }
    if ($sub -eq 'push') { Stop-Tool "'git push' publishes commits." }
    if ($sub -eq 'reset' -and $rest -match '\s--hard\b') { Stop-Tool "'git reset --hard' discards work." }
    if ($sub -eq 'clean' -and $rest -match '\s(-[a-zA-Z]*f[a-zA-Z]*|--force)\b') { Stop-Tool "'git clean -f' deletes untracked files." }
    if ($sub -eq 'stash' -and $rest -match '\s(drop|clear)\b') { Stop-Tool "'git stash $($Matches[1])' discards stashed work." }
    if ($sub -eq 'branch' -and ($rest -cmatch '\s-[a-zA-Z]*D' -or ($rest -match '\s(-d|--delete)\b' -and $rest -match '\s(-f|--force)\b'))) {
        Stop-Tool "force-deleting a branch discards commits."
    }
}

Write-HookResult $false ''
