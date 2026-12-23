# Starts the local dev stack and waits until every service is healthy.
#
# Usage (from anywhere):
#   .\docker\up.ps1                    # start (creates .env on first run)
#   .\docker\up.ps1 -SkipUserSecrets   # don't touch the API/Worker/Processing user-secrets
#   .\docker\up.ps1 -SkipMigrations    # don't apply the EF Core migrations
#
# Idempotent: safe to run again; it only (re)creates containers whose config changed, and applies
# only the migrations the database doesn't have yet (none on an up-to-date database). Keycloak
# imports its realm by itself; the database schema comes from the migrations, so a stack wiped with
# down.ps1 -Volumes is usable again after one run.

[CmdletBinding()]
param(
  [switch] $SkipUserSecrets,
  [switch] $SkipMigrations,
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

$connectionString = "Host=localhost;Port=5432;Database=$($config.POSTGRES_DB);Username=$($config.POSTGRES_USER);Password=$($config.POSTGRES_PASSWORD)"

# Create or update the database schema. dotnet-ef builds the API first, which fails while the API
# or Worker is running (their files are locked).
if (-not $SkipMigrations) {
  Write-Host 'Applying EF Core migrations (builds the API first)...' -ForegroundColor Cyan
  Push-Location $script:RepoRoot
  try {
    & dotnet tool restore | Out-Null
    if ($LASTEXITCODE -ne 0) {
      throw 'dotnet tool restore failed (the dotnet-ef local tool is needed for the migrations).'
    }

    & dotnet dotnet-ef database update --project src/Scrinium.Infrastructure --startup-project src/Scrinium.API --connection $connectionString
    if ($LASTEXITCODE -ne 0) {
      throw 'Applying the migrations failed. If the build failed, stop the API and Worker and run up.ps1 again, or pass -SkipMigrations.'
    }
  }
  finally {
    Pop-Location
  }
}

# Point the API, Worker and processing worker at the dev database via user-secrets (stored outside the repo).
if (-not $SkipUserSecrets) {
  foreach ($project in @('src\Scrinium.API', 'src\Scrinium.Worker', 'src\Scrinium.Processing')) {
    & dotnet user-secrets set 'ConnectionStrings:DefaultConnection' $connectionString --project (Join-Path $script:RepoRoot $project) | Out-Null
    if ($LASTEXITCODE -ne 0) {
      throw "Setting user-secrets for $project failed."
    }
  }
  Write-Host 'User-secrets: ConnectionStrings:DefaultConnection set for Scrinium.API, Scrinium.Worker and Scrinium.Processing.' -ForegroundColor DarkGray

  # The API reads each user's group ids from Keycloak's admin API as the realm's scrinium-membership client.
  $membershipSecret = $config.SCRINIUM_MEMBERSHIP_CLIENT_SECRET
  if ([string]::IsNullOrWhiteSpace($membershipSecret)) {
    throw 'SCRINIUM_MEMBERSHIP_CLIENT_SECRET is missing from .env: copy it from .env.example.'
  }
  & dotnet user-secrets set 'Authentication:Providers:0:Keycloak:ClientSecret' $membershipSecret --project (Join-Path $script:RepoRoot 'src\Scrinium.API') | Out-Null
  if ($LASTEXITCODE -ne 0) {
    throw 'Setting the membership client secret for Scrinium.API failed.'
  }
  Write-Host 'User-secrets: Authentication:Providers:0:Keycloak:ClientSecret set for Scrinium.API.' -ForegroundColor DarkGray
}

# Give OpenSearch Dashboards an index pattern for the 'scrinium' index and make it the default, so
# Discover works without setup. A fixed id plus overwrite makes this idempotent; the pattern lives in
# the node's .kibana index, so down.ps1 -Volumes deletes it and the next run creates it again. It can
# exist before the Worker creates the index: Dashboards loads the field list when it opens the pattern.
$dashboardsHeaders = @{ 'osd-xsrf' = 'true' }
$indexPattern = @{ attributes = @{ title = 'scrinium'; timeFieldName = 'uploaded_at' } } | ConvertTo-Json -Compress
Invoke-RestMethod -Method Post -Uri 'http://localhost:5601/api/saved_objects/index-pattern/scrinium?overwrite=true' `
  -Headers $dashboardsHeaders -ContentType 'application/json' -Body $indexPattern | Out-Null
$defaultIndex = @{ changes = @{ defaultIndex = 'scrinium' } } | ConvertTo-Json -Compress
Invoke-RestMethod -Method Post -Uri 'http://localhost:5601/api/opensearch-dashboards/settings' `
  -Headers $dashboardsHeaders -ContentType 'application/json' -Body $defaultIndex | Out-Null
Write-Host 'OpenSearch Dashboards: index pattern ''scrinium'' (time field uploaded_at) set as default.' -ForegroundColor DarkGray

Write-Host ''
Write-Host 'Scrinium dev stack is up (details: docker/README.md)' -ForegroundColor Green
Write-Host "  pgAdmin     http://localhost:5050          (no login; server 'Scrinium (dev)' preconfigured)"
Write-Host "  PostgreSQL  localhost:5432                 db '$($config.POSTGRES_DB)', user '$($config.POSTGRES_USER)'"
Write-Host '  OpenSearch  http://localhost:9200/         index ''scrinium'' (created by the Worker; no login, dev only)'
Write-Host '  Dashboards  http://localhost:5601/         OpenSearch Dashboards (Discover, Dev Tools; no login, dev only)'
Write-Host '  SeaweedFS   http://localhost:8888/         filer   (master UI: http://localhost:9333)'
Write-Host '  Gotenberg   http://localhost:3000/         Office/text to PDF (processing worker only)'
Write-Host '  Tika        http://localhost:9998/         metadata and page text (processing worker only)'
Write-Host "  Keycloak    http://localhost:8180/admin    admin '$($config.KEYCLOAK_ADMIN)', realm 'scrinium' (users 'admin' and 'user')"
Write-Host ''
Write-Host 'Dev token for the API:  .\docker\get-dev-token.ps1' -ForegroundColor Cyan
Write-Host 'Stop:                   .\docker\down.ps1      (add -Volumes to wipe all data)' -ForegroundColor Cyan
