# Search load (ADMIN-4): searches the API the way desktop users do (the first page, the filter counts, sometimes the next
# page and similar documents), so a demo has something to show. It measures nothing itself beyond a progress line: watch
# Admin > System status, "Searches (last 30 minutes)".
#
# Prerequisites (each in its own terminal, as for ui-live-check.ps1), and some documents to find:
#   .\docker\up.ps1
#   dotnet run --project src\Scrinium.API --launch-profile http
#   dotnet run --project src\Scrinium.Worker
#   .\docker\seed-sample-data.ps1                    # needs the processing worker too
#
# Usage:
#   .\docker\search-load.ps1                         # 10 minutes, 60 user searches a minute in a wave; Ctrl+C ends it
#   .\docker\search-load.ps1 -Duration 2m            # shorter
#   .\docker\search-load.ps1 -Rate 300 -Pattern steady
#   .\docker\search-load.ps1 -Users user -Seed 7     # only the dev user "user", other searches
#
# Exits 0 when the run ended (or Ctrl+C ended it) with at most 1% of the requests failed, 1 when more failed or the API
# can't be reached, 2 for bad arguments.

[CmdletBinding()]
param(
  [string] $Duration = '10m',
  [int] $Rate = 60,
  [string] $Pattern = 'wave',
  [int] $MaxInFlight = 8,
  [string] $Users = 'both',
  [int] $Seed = 1,
  [string] $Api = 'http://localhost:5233/'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src\Scrinium.DocumentGenerator'
$invariant = [System.Globalization.CultureInfo]::InvariantCulture

$toolArgs = @(
  'search-load',
  '--duration', $Duration,
  '--rate', $Rate.ToString($invariant),
  '--pattern', $Pattern,
  '--max-in-flight', $MaxInFlight.ToString($invariant),
  '--users', $Users,
  '--seed', $Seed.ToString($invariant),
  '--api', $Api)

Push-Location $repoRoot
try {
  # Any HTTP answer, even 401, means the API is up; no answer means it isn't.
  try {
    $null = Invoke-WebRequest -Uri ([Uri]::new([Uri]$Api, 'api/search')) -Method Get -SkipHttpErrorCheck -TimeoutSec 10
  }
  catch {
    Write-Host "The API at $Api does not answer. Start the dev stack and the services first:" -ForegroundColor Red
    Write-Host '  .\docker\up.ps1'
    Write-Host '  dotnet run --project src\Scrinium.API --launch-profile http'
    Write-Host '  dotnet run --project src\Scrinium.Worker'
    exit 1
  }

  # Tokens go to the child process through the environment only; the refresh tokens let a long run renew them.
  $tokens = @{}
  if ($Users -ne 'admin') {
    $user = & "$PSScriptRoot\get-dev-token.ps1" -Raw
    $tokens['SCRINIUM_SEED_USER_TOKEN'] = $user.access_token
    $tokens['SCRINIUM_SEED_USER_REFRESH_TOKEN'] = $user.refresh_token
  }
  if ($Users -ne 'user') {
    $admin = & "$PSScriptRoot\get-dev-token.ps1" -User admin -Raw
    $tokens['SCRINIUM_SEED_ADMIN_TOKEN'] = $admin.access_token
    $tokens['SCRINIUM_SEED_ADMIN_REFRESH_TOKEN'] = $admin.refresh_token
  }

  $previous = @{}
  foreach ($name in $tokens.Keys) {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name)
    [Environment]::SetEnvironmentVariable($name, $tokens[$name])
  }
  try {
    & dotnet run --project $project -- @toolArgs
    $exitCode = $LASTEXITCODE
  }
  finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
  }

  Write-Host "search-load: exit code $exitCode"
  exit $exitCode
}
finally {
  Pop-Location
}
