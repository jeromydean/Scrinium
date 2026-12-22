# Container tests (TEST-2): runs tests/Scrinium.Containers.Tests against real PostgreSQL, Solr and
# SeaweedFS containers that the tests start themselves (Testcontainers). Works with Podman or Docker;
# the dev stack may be up or down (the containers use random ports and their own data).
#
# Usage:
#   .\docker\container-tests.ps1                                  # every test in the project
#   .\docker\container-tests.ps1 -Filter OutboxClaimTests          # dotnet test --filter (FullyQualifiedName~ when no operator)
#   .\docker\container-tests.ps1 -TimeoutMinutes 30                # stop the run after 30 minutes (default 15)
#   .\docker\container-tests.ps1 -NoBuild                          # skip the build
#
# What it does:
#   - finds the container runtime's Docker-compatible endpoint and sets DOCKER_HOST (an existing
#     DOCKER_HOST wins); with Podman it also sets TESTCONTAINERS_RYUK_DISABLED=true (rootless Podman
#     can't give Ryuk the privileged socket mount it needs);
#   - sets SCRINIUM_CONTAINER_TESTS=1 (without it the tests are skipped) and a session id that every
#     container is labelled with (scrinium.tests.session=<id>);
#   - runs dotnet test and kills it after -TimeoutMinutes, because a hung xUnit v3 test is not stopped
#     by --blame-hang-timeout (ISSUE-10);
#   - removes any container still labelled with this run's session id (only those).
#
# Exits 0 when every test passes, 1 when a test fails, the run times out or the runtime can't be
# reached, 2 for bad arguments.

[CmdletBinding()]
param(
  [string] $Filter,
  [int] $TimeoutMinutes = 15,
  [switch] $NoBuild
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'tests\Scrinium.Containers.Tests'
$sessionLabel = 'scrinium.tests.session'
$services = @('postgres', 'solr', 'opensearch', 'seaweedfs', 'gotenberg')

if ($TimeoutMinutes -lt 1) {
  Write-Host '-TimeoutMinutes must be 1 or more.' -ForegroundColor Red
  exit 2
}

function Get-Runtime {
  if (Get-Command podman -ErrorAction SilentlyContinue) { return 'podman' }
  if (Get-Command docker -ErrorAction SilentlyContinue) { return 'docker' }
  return $null
}

function Get-PodmanEndpoint {
  # Windows and macOS run Podman in a machine; Linux talks to the local service socket.
  if ($IsWindows) {
    $pipe = (& podman machine inspect --format '{{.ConnectionInfo.PodmanPipe.Path}}' 2>$null | Select-Object -First 1)
    if ($LASTEXITCODE -ne 0 -or -not $pipe) { return $null }
    # \\.\pipe\name -> npipe://./pipe/name (the form Docker.DotNet accepts).
    return 'npipe:' + ($pipe.Trim() -replace '\\', '/')
  }
  if ($IsMacOS) {
    $socket = (& podman machine inspect --format '{{.ConnectionInfo.PodmanSocket.Path}}' 2>$null | Select-Object -First 1)
  }
  else {
    $socket = (& podman info --format '{{.Host.RemoteSocket.Path}}' 2>$null | Select-Object -First 1)
  }
  if ($LASTEXITCODE -ne 0 -or -not $socket) { return $null }
  $socket = $socket.Trim()
  if ($socket.StartsWith('unix://')) { return $socket }
  return 'unix://' + $socket
}

function Get-ComposeImages {
  # The services' images from docker-compose.yml (ContainerImagesTests keeps the tests' copy equal).
  $images = @()
  $service = $null
  foreach ($line in Get-Content -LiteralPath (Join-Path $repoRoot 'docker-compose.yml')) {
    if ($line -match '^  ([A-Za-z0-9_-]+):\s*$') { $service = $Matches[1]; continue }
    if ($service -and ($services -contains $service) -and $line -match '^    image:\s*(\S+)') { $images += $Matches[1] }
  }
  return $images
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

$saved = @{}
foreach ($name in 'DOCKER_HOST', 'TESTCONTAINERS_RYUK_DISABLED', 'SCRINIUM_CONTAINER_TESTS', 'SCRINIUM_CONTAINER_TESTS_SESSION') {
  $saved[$name] = [Environment]::GetEnvironmentVariable($name)
}

$session = [guid]::NewGuid().ToString('N')
$exitCode = 1
try {
  if (-not $env:DOCKER_HOST -and $runtime -eq 'podman') {
    $endpoint = Get-PodmanEndpoint
    if (-not $endpoint) {
      Write-Host 'Could not find the Podman endpoint (podman machine inspect / podman info).' -ForegroundColor Red
      exit 1
    }
    $env:DOCKER_HOST = $endpoint
  }
  if ($runtime -eq 'podman') {
    $env:TESTCONTAINERS_RYUK_DISABLED = 'true'
  }
  $env:SCRINIUM_CONTAINER_TESTS = '1'
  $env:SCRINIUM_CONTAINER_TESTS_SESSION = $session

  Write-Host "Container tests: runtime $runtime, DOCKER_HOST=$($env:DOCKER_HOST), session $session" -ForegroundColor Cyan

  # Pull missing images now, so a first pull doesn't count against the tests' 2-minute start limit.
  foreach ($image in Get-ComposeImages) {
    & $runtime image inspect $image *> $null
    if ($LASTEXITCODE -ne 0) {
      Write-Host "Pulling $image"
      & $runtime pull $image
      if ($LASTEXITCODE -ne 0) {
        Write-Host "Pulling $image failed." -ForegroundColor Red
        exit 1
      }
    }
  }

  $testArgs = @('test', $project, '--nologo', '-v', 'q', '--tl:off', '--blame-hang-timeout', '2m', '--blame-hang-dump-type', 'none')
  if ($NoBuild) { $testArgs += '--no-build' }
  if ($Filter) {
    $expression = if ($Filter -match '[=~!&|]') { $Filter } else { "FullyQualifiedName~$Filter" }
    $testArgs += @('--filter', $expression, '--', 'RunConfiguration.TreatNoTestsAsError=true')
  }

  # A Process with ArgumentList quotes each argument itself; output goes straight to this console.
  $startInfo = [System.Diagnostics.ProcessStartInfo]::new('dotnet')
  foreach ($arg in $testArgs) { $startInfo.ArgumentList.Add($arg) }
  $startInfo.UseShellExecute = $false
  $startInfo.WorkingDirectory = $repoRoot
  $process = [System.Diagnostics.Process]::Start($startInfo)
  if ($process.WaitForExit([int]([TimeSpan]::FromMinutes($TimeoutMinutes).TotalMilliseconds))) {
    $exitCode = if ($process.ExitCode -eq 0) { 0 } else { 1 }
  }
  else {
    Write-Host "The test run took longer than $TimeoutMinutes minutes; stopping it." -ForegroundColor Red
    $process.Kill($true)
    $process.WaitForExit()
    $exitCode = 1
  }
}
finally {
  # With Ryuk off the fixtures remove their containers; this catches what a killed run left behind.
  $left = @(& $runtime ps -aq --filter "label=$sessionLabel=$session" 2>$null | Where-Object { $_ })
  if ($left.Count -gt 0) {
    Write-Host "Removing $($left.Count) container(s) left by session $session" -ForegroundColor Yellow
    & $runtime rm -f @left *> $null
  }

  foreach ($name in $saved.Keys) {
    [Environment]::SetEnvironmentVariable($name, $saved[$name])
  }
}

if ($exitCode -eq 0) {
  Write-Host 'Container tests passed.' -ForegroundColor Green
}
else {
  Write-Host 'Container tests failed.' -ForegroundColor Red
}
exit $exitCode
