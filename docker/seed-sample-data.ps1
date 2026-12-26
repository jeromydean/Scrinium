# Sample document set (TEST-5): loads synthetic business and medical documents through the API, as user uploads,
# or writes the same documents to a folder for benchmarking another system. The same seed always gives the same set.
#
# Prerequisites for loading (each in its own terminal, as for ui-live-check.ps1):
#   .\docker\up.ps1
#   dotnet run --project src\Scrinium.API --launch-profile http
#   dotnet run --project src\Scrinium.Worker
#   dotnet run --project src\Scrinium.Processing
# Export mode (-OutputFolder) needs none of them.
#
# Usage:
#   .\docker\seed-sample-data.ps1                          # documents 1 to 1000; a second run says "already loaded"
#   .\docker\seed-sample-data.ps1 -Count 100000            # extends an earlier, smaller set (resumes after Ctrl+C)
#   .\docker\seed-sample-data.ps1 -ScanShare 0.1           # 10% of the background documents as scans (OCR load)
#   .\docker\seed-sample-data.ps1 -Count 1000000 -Fast     # quick demo set: documents 101 and up are one-page text PDFs
#                                                          # (no conversion, no OCR); the 100 core documents stay as designed
#   .\docker\seed-sample-data.ps1 -Uploads 8               # files sent at once (default 4); processing speed is set by
#                                                          # Processing__Concurrency where the processing worker starts
#   .\docker\seed-sample-data.ps1 -SpreadDays 0           # keep the real upload dates (default: spread over 190 days)
#   .\docker\seed-sample-data.ps1 -Force                   # ignore the progress file and load the set again
#   .\docker\seed-sample-data.ps1 -OutputFolder C:\export  # write files, manifest.csv and expected-searches.json
#
# About 30% of the background PDFs and scans carry a barcode, picked at random from the seed (ING-8).
#
# New documents get types, Tags and Access tags; the lists are created when missing. The upload dates are spread over the
# last -SpreadDays days. The server alone sets that date, so the tool changes it afterwards in the local dev database
# (connection from .env) and has the search index rebuilt, because the index learns the change no other way.
#
# Fresh data: .\docker\down.ps1 -Volumes; .\docker\up.ps1; start the three services; run this script.
# Exits 0 when everything was loaded (or written), 1 on a failure, 2 for bad arguments.

[CmdletBinding()]
param(
  [int] $Count = 1000,
  [int] $Seed = 1,
  [double] $ScanShare = 0,
  [switch] $Fast,
  [int] $MaxInFlight = 0,
  [ValidateRange(0, 64)] [int] $Uploads = 0,
  [ValidateRange(0, 730)] [int] $SpreadDays = 190,
  [switch] $Force,
  [string] $Api = 'http://localhost:5233/',
  [string] $OutputFolder
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src\Scrinium.DocumentGenerator'
$invariant = [System.Globalization.CultureInfo]::InvariantCulture

$toolArgs = @('seed', '--count', $Count.ToString($invariant), '--seed', $Seed.ToString($invariant), '--scan-share', $ScanShare.ToString($invariant))
if ($Force) { $toolArgs += '--force' }
if ($Fast) { $toolArgs += '--fast' }

Push-Location $repoRoot
try {
  if ($OutputFolder) {
    if ($MaxInFlight -gt 0 -or $Uploads -gt 0 -or $PSBoundParameters.ContainsKey('Api') -or $PSBoundParameters.ContainsKey('SpreadDays')) {
      Write-Host '-MaxInFlight, -Uploads, -SpreadDays and -Api are for loading and cannot be used with -OutputFolder.' -ForegroundColor Red
      exit 2
    }

    # Nothing needs to be running; build if needed, so this also works on a machine that hasn't built yet.
    & dotnet run --project $project -- @toolArgs --output ([System.IO.Path]::GetFullPath($OutputFolder))
    $exitCode = $LASTEXITCODE
    Write-Host "seed-sample-data: exit code $exitCode"
    exit $exitCode
  }

  # The dates are changed in this machine's dev database, which another machine's API doesn't use.
  if ($SpreadDays -gt 0 -and ([Uri]$Api).Host -notin 'localhost', '127.0.0.1') {
    Write-Host "Upload dates can only be spread in the local dev stack, and $Api isn't local. Pass -SpreadDays 0." -ForegroundColor Red
    exit 2
  }

  # Any HTTP answer, even 401, means the API is up; no answer means it isn't.
  try {
    $null = Invoke-WebRequest -Uri ([Uri]::new([Uri]$Api, 'api/search')) -Method Get -SkipHttpErrorCheck -TimeoutSec 10
  }
  catch {
    Write-Host "The API at $Api does not answer. Start the dev stack and the services first:" -ForegroundColor Red
    Write-Host '  .\docker\up.ps1'
    Write-Host '  dotnet run --project src\Scrinium.API --launch-profile http'
    Write-Host '  dotnet run --project src\Scrinium.Worker'
    Write-Host '  dotnet run --project src\Scrinium.Processing'
    exit 1
  }

  # Tokens go to the child process through the environment only; the refresh tokens let a long run renew them.
  $user = & "$PSScriptRoot\get-dev-token.ps1" -Raw
  $admin = & "$PSScriptRoot\get-dev-token.ps1" -User admin -Raw

  $toolArgs += @('--api', $Api, '--spread-days', $SpreadDays.ToString($invariant))
  if ($MaxInFlight -gt 0) { $toolArgs += @('--max-in-flight', $MaxInFlight.ToString($invariant)) }

  if ($Uploads -gt 0) { $toolArgs += @('--uploads', $Uploads.ToString($invariant)) }

  . "$PSScriptRoot\DevStack.ps1"
  $config = Read-DotEnv
  $database = "Host=localhost;Port=5432;Database=$($config.POSTGRES_DB);Username=$($config.POSTGRES_USER);Password=$($config.POSTGRES_PASSWORD)"

  $names = 'SCRINIUM_SEED_DATABASE', 'SCRINIUM_SEED_USER_TOKEN', 'SCRINIUM_SEED_ADMIN_TOKEN', 'SCRINIUM_SEED_USER_REFRESH_TOKEN', 'SCRINIUM_SEED_ADMIN_REFRESH_TOKEN'
  $previous = @{}
  foreach ($name in $names) { $previous[$name] = [Environment]::GetEnvironmentVariable($name) }
  $env:SCRINIUM_SEED_DATABASE = $database
  $env:SCRINIUM_SEED_USER_TOKEN = $user.access_token
  $env:SCRINIUM_SEED_ADMIN_TOKEN = $admin.access_token
  $env:SCRINIUM_SEED_USER_REFRESH_TOKEN = $user.refresh_token
  $env:SCRINIUM_SEED_ADMIN_REFRESH_TOKEN = $admin.refresh_token
  try {
    & dotnet run --project $project --no-build -- @toolArgs
    $exitCode = $LASTEXITCODE
  }
  finally {
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
  }

  Write-Host "seed-sample-data: exit code $exitCode"
  exit $exitCode
}
finally {
  Pop-Location
}