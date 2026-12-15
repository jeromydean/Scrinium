# Cline PostToolUse hook (Windows). Cline 4.1.28 runs this after every tool call:
#   powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File PostToolUse.ps1
# Input on stdin:  { taskId, preToolUse?, postToolUse: { toolName, parameters: {..strings..}, result, success, executionTimeMs } }
# Output on stdout: { cancel, errorMessage?, contextModification? }
#   cancel: true             -> stops the task and shows errorMessage to the user.
#   contextModification text -> appended to the model's context for its next step.
#
# Purpose: break tool-call loops, which small local models fall into.
#   1. Failed `editor` edits: after each failure, tell the model the most likely cause (line-number
#      prefixes copied from read_files, or text that doesn't match exactly). After 4 failed edits in a
#      row on the same file, stop the task.
#   2. The same tool call with identical arguments 3 times in a row: stop the task.
# State is kept per task in %TEMP%\cline-loop-guard\<taskId>.json.
# If this script fails, Cline carries on as if it weren't there.
# Must stay compatible with Windows PowerShell 5.1 and PowerShell 7.

$ErrorActionPreference = 'Stop'

$MaxEditFailuresPerFile = 4
$MaxIdenticalCalls = 3

function Write-HookResult([bool]$Cancel, [string]$Message, [string]$Context) {
    $result = @{ cancel = $Cancel }
    if ($Message) { $result.errorMessage = $Message }
    if ($Context) { $result.contextModification = $Context }
    [Console]::Out.Write(($result | ConvertTo-Json -Compress))
    exit 0
}

try {
    $hookInput = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $post = $hookInput.postToolUse
    if (-not $post) { Write-HookResult $false '' '' }

    $tool = [string]$post.toolName
    $params = $post.parameters
    $taskId = ([string]$hookInput.taskId) -replace '[^A-Za-z0-9_-]', '_'
    if (-not $taskId) { $taskId = 'unknown' }

    # ---- load per-task state (with a short retry in case parallel tool calls race on the file)
    $dir = Join-Path ([System.IO.Path]::GetTempPath()) 'cline-loop-guard'
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force $dir | Out-Null }
    $stateFile = Join-Path $dir "$taskId.json"
    $state = $null
    for ($i = 0; $i -lt 5 -and $null -eq $state; $i++) {
        try {
            if (Test-Path $stateFile) { $state = Get-Content $stateFile -Raw | ConvertFrom-Json } else { $state = [pscustomobject]@{} }
        } catch { Start-Sleep -Milliseconds 50 }
    }
    if ($null -eq $state) { $state = [pscustomobject]@{} }
    foreach ($name in 'lastSignature', 'sameCount', 'editFailures') {
        if (-not ($state.PSObject.Properties.Name -contains $name)) { $state | Add-Member -NotePropertyName $name -NotePropertyValue $null }
    }
    if ($null -eq $state.editFailures) { $state.editFailures = [pscustomobject]@{} }
    if ($null -eq $state.sameCount) { $state.sameCount = 0 }

    # ---- 2. identical consecutive calls
    $pairs = @($params.PSObject.Properties | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" })
    $raw = "$tool`n" + ($pairs -join "`n")
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $signature = [System.BitConverter]::ToString($sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($raw))).Replace('-', '')
    if ($state.lastSignature -eq $signature) { $state.sameCount = [int]$state.sameCount + 1 } else { $state.sameCount = 1 }
    $state.lastSignature = $signature

    $cancel = $false
    $message = ''
    $context = ''

    if ([int]$state.sameCount -ge $MaxIdenticalCalls) {
        $cancel = $true
        $message = "Stopped by .clinerules/hooks/PostToolUse.ps1: '$tool' was called $($state.sameCount) times in a row with identical arguments (a loop). Start a new task, or give the model more specific guidance."
    }
    elseif ([int]$state.sameCount -eq ($MaxIdenticalCalls - 1)) {
        $context = "Loop guard: you just made the exact same '$tool' call twice in a row. Repeating it will not change the result, and a third identical call stops the task. Change your approach, or use ask_question."
    }

    # ---- 1. editor failures per file
    if (-not $cancel -and $tool -in @('editor', 'replace_in_file', 'apply_patch')) {
        $path = [string]$params.path
        if (-not $path) { $path = '(unknown)' }
        $key = $path.ToLowerInvariant()
        $resultText = [string]$post.result
        $failed = (-not $post.success) -or ($resultText -match 'No replacement performed')

        $current = 0
        if ($state.editFailures.PSObject.Properties.Name -contains $key) { $current = [int]$state.editFailures.$key }

        if ($failed) {
            $current++
            $state.editFailures | Add-Member -NotePropertyName $key -NotePropertyValue $current -Force

            $oldText = [string]$params.old_text
            if ($current -ge $MaxEditFailuresPerFile) {
                $cancel = $true
                $message = "Stopped by .clinerules/hooks/PostToolUse.ps1: $current failed edits in a row on '$path'. The model's old_text keeps not matching the file. Start a new task and point it at the exact lines to change."
            }
            elseif ($oldText -match '(?m)^\s*\d+\s\|\s') {
                $context += "`nEdit failed ($current of $MaxEditFailuresPerFile allowed): your old_text contains line-number prefixes like '12 | ' copied from read_files. Those are not in the file. Copy only the code after the '| ', with its exact indentation, and try again."
            }
            elseif ($resultText -match 'multiple occurrences') {
                $context += "`nEdit failed ($current of $MaxEditFailuresPerFile allowed): old_text matches more than one place. Add a few more surrounding lines so it is unique."
            }
            else {
                $context += "`nEdit failed ($current of $MaxEditFailuresPerFile allowed): old_text is not in '$path' exactly. Do not retry from memory. Call read_files on that file (use start_line/end_line around the target), then copy 3-10 lines exactly as shown after the '| ' (same indentation and spacing, no line numbers)."
            }
        }
        elseif ($current -gt 0) {
            $state.editFailures | Add-Member -NotePropertyName $key -NotePropertyValue 0 -Force
        }
    }

    # ---- save state; clean up when the task is being stopped
    if ($cancel) {
        Remove-Item -LiteralPath $stateFile -Force -ErrorAction SilentlyContinue
    } else {
        for ($i = 0; $i -lt 5; $i++) {
            try { [System.IO.File]::WriteAllText($stateFile, ($state | ConvertTo-Json -Compress -Depth 5)); break } catch { Start-Sleep -Milliseconds 50 }
        }
    }

    # Housekeeping: drop state files older than 2 days.
    Get-ChildItem -LiteralPath $dir -Filter '*.json' -ErrorAction SilentlyContinue |
        Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-2) } |
        Remove-Item -Force -ErrorAction SilentlyContinue

    Write-HookResult $cancel $message $context.Trim()
}
catch {
    Write-HookResult $false '' ''
}
