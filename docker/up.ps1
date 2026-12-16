# Starts the local dev stack and waits until every service is healthy.
#
# Usage (from anywhere):
#   .\docker\up.ps1                    # start (creates .env on first run)
#   .\docker\up.ps1 -SkipUserSecrets   # don't touch the API/Worker user-secrets
#
# Idempotent: safe to run again; it only (re)creates containers whose config changed.

[CmdletBinding()]
param(
  [switch] $SkipUserSecrets,
  [int] $WaitTimeoutSeconds = 300
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\DevStack.ps1"

Test-PodmanMachineRunning
Initialize-DotEnv | Out-Null
$config = Read-DotEnv

$compose = Get-ComposeCommand
Write-Host "Starting the stack with $($compose -join ' ') (first run downloads images)..." -ForegroundColor Cyan
Invoke-Compose 'up', '-d', '--wait', '--wait-timeout', "$WaitTimeoutSeconds"

# Point the API and Worker at the dev database via user-secrets (stored outside the repo).
if (-not $SkipUserSecrets) {
  $connectionString = "Host=localhost;Port=5432;Database=$($config.POSTGRES_DB);Username=$($config.POSTGRES_USER);Password=$($config.POSTGRES_PASSWORD)"
  foreach ($project in @('src\Scrinium.API', 'src\Scrinium.Worker')) {
    & dotnet user-secrets set 'ConnectionStrings:DefaultConnection' $connectionString --project (Join-Path $script:RepoRoot $project) | Out-Null
    if ($LASTEXITCODE -ne 0) {
      throw "Setting user-secrets for $project failed."
    }
  }
  Write-Host 'User-secrets: ConnectionStrings:DefaultConnection set for Scrinium.API and Scrinium.Worker.' -ForegroundColor DarkGray
}

Write-Host ''
Write-Host 'Scrinium dev stack is up (details: docker/README.md)' -ForegroundColor Green
Write-Host "  pgAdmin     http://localhost:5050          (no login; server 'Scrinium (dev)' preconfigured)"
Write-Host "  PostgreSQL  localhost:5432                 db '$($config.POSTGRES_DB)', user '$($config.POSTGRES_USER)'"
Write-Host '  Solr        http://localhost:8983/solr/    core ''scrinium'''
Write-Host '  SeaweedFS   http://localhost:8888/         filer   (master UI: http://localhost:9333)'
Write-Host "  Keycloak    http://localhost:8180/admin    admin '$($config.KEYCLOAK_ADMIN)', realm 'scrinium'"
Write-Host ''
Write-Host 'Dev token for the API:  .\docker\get-dev-token.ps1' -ForegroundColor Cyan
Write-Host 'Stop:                   .\docker\down.ps1      (add -Volumes to wipe all data)' -ForegroundColor Cyan
