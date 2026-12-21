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
#   .\docker\ui-live-check.ps1                       # every check, as devuser
#   .\docker\ui-live-check.ps1 -Only thumbnails      # one check
#   .\docker\ui-live-check.ps1 -Output C:\temp\shots # where screenshots go (default: the tool's screenshots\ folder)
#
# Exits 0 when every check passes, 1 when one fails or the stack isn't ready, 2 for bad arguments.

[CmdletBinding()]
param(
  [string] $ApiUrl = 'http://localhost:5233/',
  [string] $User,
  [string] $Only,
  [string] $Output,
  [switch] $NoBuild
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src\Scrinium.Desktop.LiveCheck'

# The refresh token lets the client renew against Keycloak (the 'renewal' check, UI-6).
$response = if ($User) { & "$PSScriptRoot\get-dev-token.ps1" -User $User -Raw } else { & "$PSScriptRoot\get-dev-token.ps1" -Raw }

$toolArgs = @('--api-url', $ApiUrl)
if ($Only) { $toolArgs += @('--only', $Only) }
if ($Output) { $toolArgs += @('--output', $Output) }

$runArgs = @('run', '--project', $project)
if ($NoBuild) { $runArgs += '--no-build' }

$previous = $env:SCRINIUM_LIVE_TOKEN
$previousRefresh = $env:SCRINIUM_LIVE_REFRESH_TOKEN
$env:SCRINIUM_LIVE_TOKEN = $response.access_token
$env:SCRINIUM_LIVE_REFRESH_TOKEN = $response.refresh_token
try {
  & dotnet @runArgs -- @toolArgs
  $exitCode = $LASTEXITCODE
}
finally {
  $env:SCRINIUM_LIVE_TOKEN = $previous
  $env:SCRINIUM_LIVE_REFRESH_TOKEN = $previousRefresh
}

exit $exitCode
