# Search ACL benchmark (SEARCH-7): runs src/Scrinium.SearchBenchmark against its own Solr container,
# scrinium-bench-solr (the docker-compose.yml Solr image, core scrinium-bench, host port 8984, volume
# scrinium-bench-solr). It is separate from the dev stack's scrinium-solr and works whether the dev
# stack is up or not. The index survives between runs: generate once, run as often as you like.
#
# Usage:
#   .\docker\search-benchmark.ps1                              # generate 10M sheets, then measure (hours)
#   .\docker\search-benchmark.ps1 -Phase generate              # only load the data
#   .\docker\search-benchmark.ps1 -Phase run                   # only measure; writes docs/benchmarks/SEARCH-7.md
#   .\docker\search-benchmark.ps1 -Sheets 200000 -Seed 3       # another size or seed (run must use the same)
#   .\docker\search-benchmark.ps1 -Heap 6g                     # Solr heap (recreates the container, keeps the data)
#   .\docker\search-benchmark.ps1 -Phase run -- --requests 10 --variants AE   # extra tool options after --
#   .\docker\search-benchmark.ps1 -Remove                      # delete the container and its volume, nothing else
#
# Exits 0 when done, 1 when it failed (including a hit-count mismatch), 2 for bad arguments.

[CmdletBinding(PositionalBinding = $false)]
param(
  [string] $Phase = 'all',
  [long] $Sheets = 10000000,
  [int] $Seed = 7,
  [string] $Heap = '4g',
  [switch] $Remove,
  [switch] $NoBuild,
  [Parameter(ValueFromRemainingArguments = $true)] [string[]] $ToolArgs
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$container = 'scrinium-bench-solr'
$volume = 'scrinium-bench-solr'
$core = 'scrinium-bench'
$port = 8984
$project = Join-Path $repoRoot 'src\Scrinium.SearchBenchmark'
$report = Join-Path $repoRoot 'docs\benchmarks\SEARCH-7.md'

if (-not $Remove) {
  if (@('generate', 'run', 'all') -notcontains $Phase.ToLowerInvariant()) {
    Write-Host "-Phase must be generate, run or all, not '$Phase'." -ForegroundColor Red
    exit 2
  }
  if ($Sheets -lt 1 -or $Sheets -gt [int]::MaxValue) {
    Write-Host '-Sheets must be from 1 to 2147483647.' -ForegroundColor Red
    exit 2
  }
  if ($Heap -notmatch '^[0-9]+[mMgG]$') {
    Write-Host "-Heap must look like 4g or 512m, not '$Heap'." -ForegroundColor Red
    exit 2
  }
}

function Get-Runtime {
  if (Get-Command podman -ErrorAction SilentlyContinue) { return 'podman' }
  if (Get-Command docker -ErrorAction SilentlyContinue) { return 'docker' }
  return $null
}

function Get-SolrImage {
  $service = $null
  foreach ($line in Get-Content -LiteralPath (Join-Path $repoRoot 'docker-compose.yml')) {
    if ($line -match '^  ([A-Za-z0-9_-]+):\s*$') { $service = $Matches[1]; continue }
    if ($service -eq 'solr' -and $line -match '^    image:\s*(\S+)') { return $Matches[1] }
  }
  throw 'No solr image in docker-compose.yml.'
}

$runtime = Get-Runtime
if (-not $runtime) {
  Write-Host 'Neither Podman nor Docker was found in PATH.' -ForegroundColor Red
  exit 1
}

& $runtime info *> $null
if ($LASTEXITCODE -ne 0) {
  $hint = if ($runtime -eq 'podman') { ' Start it with: podman machine start' } else { '' }
  Write-Host "$runtime cannot reach its engine.$hint" -ForegroundColor Red
  exit 1
}

$exists = (& $runtime ps -a --filter "name=^$container$" --format '{{.Names}}' 2>$null) -contains $container

if ($Remove) {
  if ($exists) {
    & $runtime rm -f $container *> $null
    Write-Host "Removed container $container."
  }
  & $runtime volume inspect $volume *> $null
  if ($LASTEXITCODE -eq 0) {
    & $runtime volume rm $volume *> $null
    if ($LASTEXITCODE -ne 0) {
      Write-Host "Could not remove volume $volume." -ForegroundColor Red
      exit 1
    }
    Write-Host "Removed volume $volume."
  }
  exit 0
}

# A container made with another heap is recreated; the data lives in the volume and stays.
if ($exists) {
  $envList = & $runtime inspect $container --format '{{range .Config.Env}}{{println .}}{{end}}'
  if (-not ($envList -contains "SOLR_HEAP=$Heap")) {
    Write-Host "Recreating $container with SOLR_HEAP=$Heap (the index stays in volume $volume)"
    & $runtime rm -f $container *> $null
    $exists = $false
  }
}

if (-not $exists) {
  $image = Get-SolrImage
  Write-Host "Starting $container ($image, heap $Heap, port $port)"
  & $runtime run -d --name $container -p "${port}:8983" -v "${volume}:/var/solr" -e "SOLR_HEAP=$Heap" $image solr-precreate $core | Out-Null
  if ($LASTEXITCODE -ne 0) {
    Write-Host "Starting $container failed." -ForegroundColor Red
    exit 1
  }
}
else {
  & $runtime start $container | Out-Null
}

$ready = $false
$deadline = (Get-Date).AddMinutes(5)
while ((Get-Date) -lt $deadline) {
  try {
    Invoke-RestMethod -Uri "http://localhost:$port/solr/$core/select?q=*:*&rows=0" -TimeoutSec 5 | Out-Null
    $ready = $true
    break
  }
  catch {
    Start-Sleep -Seconds 2
  }
}
if (-not $ready) {
  Write-Host "Solr in $container did not answer within 5 minutes (see: $runtime logs $container)." -ForegroundColor Red
  exit 1
}

if (-not $NoBuild) {
  dotnet build $project -c Release --nologo -v q --tl:off
  if ($LASTEXITCODE -ne 0) {
    Write-Host 'Building the benchmark failed.' -ForegroundColor Red
    exit 1
  }
}

$runArgs = @('--phase', $Phase.ToLowerInvariant(), '--sheets', "$Sheets", '--seed', "$Seed",
  '--solr-url', "http://localhost:$port/solr/", '--core', $core, '--report', $report)
if ($ToolArgs) { $runArgs += $ToolArgs }

$dll = Join-Path $project 'bin\Release\net10.0\Scrinium.SearchBenchmark.dll'
Push-Location $repoRoot
try {
  & dotnet $dll @runArgs
  $code = $LASTEXITCODE
}
finally {
  Pop-Location
}

if ($code -eq 0) {
  Write-Host 'Search benchmark done.' -ForegroundColor Green
}
else {
  Write-Host "Search benchmark failed (exit $code)." -ForegroundColor Red
}
exit $code
