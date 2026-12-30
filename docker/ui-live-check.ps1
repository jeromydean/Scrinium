# UI live check (TEST-4): uploads a fresh document through the API, then drives the real desktop
# window headless against it (src/Scrinium.Desktop.LiveCheck): real clicks, keys and screenshots.
# Agents use it to verify UI changes without the user.
#
# Prerequisites (each in its own terminal, as for e2e-smoke.ps1):
#   .\docker\up.ps1
#   dotnet run --project src\Scrinium.API --launch-profile http
#   dotnet run --project src\Scrinium.Worker
#   dotnet run --project src\Scrinium.Processing
#
# Usage:
#   .\docker\ui-live-check.ps1                       # every check, as user
#   .\docker\ui-live-check.ps1 -Only thumbnails      # one check
#   .\docker\ui-live-check.ps1 -Output C:\temp\shots # where screenshots go (default: the tool's screenshots\ folder)
#   .\docker\ui-live-check.ps1 -RealWindow           # the real-window checks (docking-webview, DOCK-1): a real window
#                                                    # with real web views and the system mouse; don't touch the mouse
#
# Before the checks, every PLAN item named by a planned part (UI-28, PlannedFeatures.cs) must still be
# open in PLAN.md: when an item ships, its planned parts are enabled and their catalog entries removed.
#
# The 'access', 'system-health', 'document-properties', 'work-properties', 'filter-exclude', 'keyboard' and 'account' checks also need a second dev user, the witness: admin when the run is as user,
# user otherwise. Its token goes in SCRINIUM_LIVE_WITNESS_TOKEN.
#
# Exits 0 when every check passes, 1 when one fails or the stack isn't ready, 2 for bad arguments.

[CmdletBinding()]
param(
  [string] $ApiUrl = 'http://localhost:5233/',
  [string] $User,
  [string] $Only,
  [string] $Output,
  [switch] $NoBuild,
  [switch] $RealWindow
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src\Scrinium.Desktop.LiveCheck'

# UI-28: nothing is shown disabled without an open PLAN item behind it.
$catalog = Get-Content -Raw (Join-Path $repoRoot 'src\Scrinium.Client\Planned\PlannedFeatures.cs')
$plan = Get-Content -Raw (Join-Path $repoRoot 'PLAN.md')
$planIds = [regex]::Matches($catalog, '"([A-Z]+-[0-9]+)"') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
$closed = @($planIds | Where-Object { $plan -notmatch ('(?m)^- \[ \] \*\*' + [regex]::Escape($_) + '\*\*') })
if ($closed.Count -gt 0) {
  Write-Host "  FAIL  planned parts: no open PLAN item for $($closed -join ', '). Enable the part and remove its PlannedFeatures entry, or reopen the item."
  exit 1
}
Write-Host "  PASS  planned parts: $($planIds.Count) PLAN items behind them are open"

# The refresh token lets the client renew against Keycloak (the 'renewal' check, UI-6).
$response = if ($User) { & "$PSScriptRoot\get-dev-token.ps1" -User $User -Raw } else { & "$PSScriptRoot\get-dev-token.ps1" -Raw }
$witness = if ($User -eq 'admin') { 'user' } else { 'admin' }
$witnessResponse = & "$PSScriptRoot\get-dev-token.ps1" -User $witness -Raw

$toolArgs = @('--api-url', $ApiUrl)
if ($Only) { $toolArgs += @('--only', $Only) }
if ($Output) { $toolArgs += @('--output', $Output) }
if ($RealWindow) { $toolArgs += '--real-window' }

$runArgs = @('run', '--project', $project)
if ($NoBuild) { $runArgs += '--no-build' }

$previous = $env:SCRINIUM_LIVE_TOKEN
$previousRefresh = $env:SCRINIUM_LIVE_REFRESH_TOKEN
$previousWitness = $env:SCRINIUM_LIVE_WITNESS_TOKEN
$env:SCRINIUM_LIVE_WITNESS_TOKEN = $witnessResponse.access_token
$env:SCRINIUM_LIVE_TOKEN = $response.access_token
$env:SCRINIUM_LIVE_REFRESH_TOKEN = $response.refresh_token
try {
  & dotnet @runArgs -- @toolArgs
  $exitCode = $LASTEXITCODE
}
finally {
  $env:SCRINIUM_LIVE_TOKEN = $previous
  $env:SCRINIUM_LIVE_REFRESH_TOKEN = $previousRefresh
  $env:SCRINIUM_LIVE_WITNESS_TOKEN = $previousWitness
}

exit $exitCode
