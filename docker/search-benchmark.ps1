# Search ACL benchmark (SEARCH-7, SEARCH-12b; OpenSearch only since SEARCH-14): runs
# src/Scrinium.SearchBenchmark against its own OpenSearch container, scrinium-bench-opensearch (the
# docker-compose.yml OpenSearch image, single node, security off, index scrinium-bench, host port 9201,
# volume scrinium-bench-opensearch). It is separate from the dev stack's scrinium-opensearch and works
# whether the dev stack is up or not. The index survives between runs: generate once, run as often as
# you like. It measures variant C (tokens on every sheet), what production does.
#
# Usage:
#   .\docker\search-benchmark.ps1                              # generate 10M sheets, then measure (hours)
#   .\docker\search-benchmark.ps1 -Phase generate              # only load the data
#   .\docker\search-benchmark.ps1 -Phase run                   # only measure; writes docs/benchmarks/search-benchmark.md
#   .\docker\search-benchmark.ps1 -Sheets 1000000 -Seed 3      # another size or seed (run must use the same)
#   .\docker\search-benchmark.ps1 -Heap 2g                     # OpenSearch heap (recreates the container, keeps the data)
#   .\docker\search-benchmark.ps1 -Phase run -- --requests 10 --title "My run"   # extra tool options after --
#   .\docker\search-benchmark.ps1 -Report docs\benchmarks\x.md  # another report file
#   .\docker\search-benchmark.ps1 -Sheets 1000000 -Report docs\benchmarks\x.md -- --suite bundles --mean-bundle-size 4
#                                                              # SEARCH-24: today's index against one with bundle entries
#   .\docker\search-benchmark.ps1 -Remove                      # delete the container and its volume, nothing else
#
# Exits 0 when done, 1 when it failed (including a hit-count mismatch), 2 for bad arguments.

[CmdletBinding(PositionalBinding = $false)]
param(
  [string] $Phase = 'all',
  [long] $Sheets = 10000000,
  [int] $Seed = 7,
  [string] $Heap = '4g',
  [string] $Report,
  [switch] $Remove,
  [switch] $NoBuild,
  [Parameter(ValueFromRemainingArguments = $true)] [string[]] $ToolArgs
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$container = 'scrinium-bench-opensearch'
$volume = $container
$index = 'scrinium-bench'
$port = 9201
$project = Join-Path $repoRoot 'src\Scrinium.SearchBenchmark'
$report = if ($Report) { $Report } else { Join-Path $repoRoot 'docs\benchmarks\search-benchmark.md' }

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

function Get-ComposeImage([string] $name) {
  $service = $null
  foreach ($line in Get-Content -LiteralPath (Join-Path $repoRoot 'docker-compose.yml')) {
    if ($line -match '^  ([A-Za-z0-9_-]+):\s*$') { $service = $Matches[1]; continue }
    if ($service -eq $name -and $line -match '^    image:\s*(\S+)') { return $Matches[1] }
  }
  throw "No $name image in docker-compose.yml."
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
$heapSetting = "OPENSEARCH_JAVA_OPTS=-Xms$Heap -Xmx$Heap"
if ($exists) {
  $envList = & $runtime inspect $container --format '{{range .Config.Env}}{{println .}}{{end}}'
  if (-not ($envList -contains $heapSetting)) {
    Write-Host "Recreating $container with $heapSetting (the index stays in volume $volume)"
    & $runtime rm -f $container *> $null
    $exists = $false
  }
}

if (-not $exists) {
  $image = Get-ComposeImage 'opensearch'
  Write-Host "Starting $container ($image, heap $Heap, port $port)"
  # Dev only, like the compose service: a single local node without TLS or login.
  & $runtime run -d --name $container -p "${port}:9200" -v "${volume}:/usr/share/opensearch/data" `
    -e 'discovery.type=single-node' -e 'DISABLE_SECURITY_PLUGIN=true' -e 'DISABLE_INSTALL_DEMO_CONFIG=true' `
    -e "OPENSEARCH_JAVA_OPTS=-Xms$Heap -Xmx$Heap" $image | Out-Null
  if ($LASTEXITCODE -ne 0) {
    Write-Host "Starting $container failed." -ForegroundColor Red
    exit 1
  }
}
else {
  & $runtime start $container | Out-Null
}

$readyUrl = "http://localhost:$port/_cluster/health?wait_for_status=yellow&timeout=5s"
$ready = $false
$deadline = (Get-Date).AddMinutes(5)
while ((Get-Date) -lt $deadline) {
  try {
    Invoke-RestMethod -Uri $readyUrl -TimeoutSec 10 | Out-Null
    $ready = $true
    break
  }
  catch {
    Start-Sleep -Seconds 2
  }
}
if (-not $ready) {
  Write-Host "OpenSearch in $container did not answer within 5 minutes (see: $runtime logs $container)." -ForegroundColor Red
  exit 1
}

if (-not $NoBuild) {
  dotnet build $project -c Release --nologo -v q --tl:off
  if ($LASTEXITCODE -ne 0) {
    Write-Host 'Building the benchmark failed.' -ForegroundColor Red
    exit 1
  }
}

$runArgs = @('--phase', $Phase.ToLowerInvariant(), '--sheets', "$Sheets", '--seed', "$Seed", '--index', $index, '--report', $report, '--opensearch-url', "http://localhost:$port/")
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
