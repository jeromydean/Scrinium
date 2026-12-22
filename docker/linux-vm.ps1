# Runs the desktop app on a real Linux machine (e.g. a Hyper-V VM) against the API and Keycloak on
# this host. Builds a self-contained linux-x64 copy, copies it to the VM over SSH, and starts it on
# the VM's desktop through an SSH tunnel that stays open until the app closes.
#
# Why a tunnel: the dev stack and the API listen on this host's loopback only, and the API accepts
# tokens only when their issuer is http://localhost:8180/realms/scrinium. Keycloak names the issuer
# after the host the client used, so the VM must reach Keycloak as localhost too. The tunnel makes
# localhost:5233 (API) and localhost:8180 (Keycloak) on the VM lead to this host. It's opened from
# here, so this host needs no firewall rule and no admin rights.
#
# One-time setup on the VM (Fedora; see docker/README.md "Linux VM"):
#   sudo dnf install openssh-server webkit2gtk4.1 libICE libSM fontconfig libicu dejavu-sans-fonts
#   sudo systemctl enable --now sshd
#   ip -4 addr show eth0        # the address to pass as -VmHost
#
# Prerequisites on this host: .\docker\up.ps1, and the API (plus the Worker and processing worker
# for search and new uploads) running as usual. Sign in to the VM's desktop as -VmUser first: the
# app is started in that desktop session.
#
# Usage:
#   .\docker\linux-vm.ps1 -VmHost 192.168.176.20 -VmUser me     # build, copy, start the app
#   .\docker\linux-vm.ps1 -VmHost 192.168.176.20 -VmUser me -NoBuild   # copy and start the last build
#   .\docker\linux-vm.ps1 -VmHost 192.168.176.20 -VmUser me -NoLaunch  # copy, then only hold the tunnel;
#                                                       # start ~/scrinium/Scrinium.Desktop on the VM yourself
#   .\docker\linux-vm.ps1 -BuildOnly                     # build into artifacts\linux-vm\publish only
#
# Exits 0 when the app ran and closed (or the build finished with -BuildOnly), 1 when a step
# failed, 2 for bad arguments.

[CmdletBinding()]
param(
  [string] $VmHost,
  [string] $VmUser,
  [string] $Configuration = 'Debug',
  [switch] $BuildOnly,
  [switch] $NoBuild,
  [switch] $NoLaunch
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src\Scrinium.Desktop'
# artifacts/ is git-ignored. Its own obj folders keep this build away from the normal Windows build.
$artifacts = Join-Path $repoRoot 'artifacts\linux-vm'
$publishDir = Join-Path $artifacts 'publish'
$tarball = Join-Path $artifacts 'scrinium-desktop.tar.gz'
$remoteTarball = 'scrinium-desktop.tar.gz'
$forwards = @('-R', '5233:127.0.0.1:5233', '-R', '8180:127.0.0.1:8180')

function Stop-WithError([string] $message, [int] $code = 1) {
  Write-Host "  FAIL  $message"
  exit $code
}

function Test-LocalPort([int] $port) {
  $client = [System.Net.Sockets.TcpClient]::new()
  try {
    return $client.ConnectAsync('127.0.0.1', $port).Wait(1000)
  }
  catch {
    return $false
  }
  finally {
    $client.Dispose()
  }
}

if ($BuildOnly -and $NoBuild) {
  Stop-WithError '-BuildOnly and -NoBuild exclude each other.' 2
}
if (-not $BuildOnly -and (-not $VmHost -or -not $VmUser)) {
  Stop-WithError '-VmHost and -VmUser are required (or pass -BuildOnly).' 2
}

if (-not $NoBuild) {
  Write-Host "Building $Configuration linux-x64 (self-contained) into $publishDir ..."
  if (Test-Path $publishDir) {
    Remove-Item -Recurse -Force $publishDir
  }
  & dotnet publish $project -c $Configuration -r linux-x64 --self-contained `
    --artifacts-path $artifacts -o $publishDir --nologo -v q --tl:off
  if ($LASTEXITCODE -ne 0) {
    Stop-WithError "dotnet publish exited with $LASTEXITCODE."
  }
  Write-Host '  PASS  build'
}
elseif (-not (Test-Path (Join-Path $publishDir 'Scrinium.Desktop'))) {
  Stop-WithError "-NoBuild: there's no build in $publishDir yet."
}

if ($BuildOnly) {
  exit 0
}

foreach ($port in 5233, 8180) {
  if (-not (Test-LocalPort $port)) {
    Write-Host "  WARN  nothing listens on localhost:$port here (5233 = API, 8180 = Keycloak); the app won't be able to sign in or search."
  }
}

# Windows' own bsdtar; PowerShell pipelines aren't safe for piping binary data into ssh.
$tar = Join-Path $env:SystemRoot 'System32\tar.exe'
& $tar -czf $tarball -C $publishDir .
if ($LASTEXITCODE -ne 0) {
  Stop-WithError "tar exited with $LASTEXITCODE."
}

$target = "$VmUser@$VmHost"
Write-Host "Copying to ${target}:~/scrinium ..."
& scp -q $tarball "${target}:$remoteTarball"
if ($LASTEXITCODE -ne 0) {
  Stop-WithError "scp exited with $LASTEXITCODE. Is sshd running on the VM (sudo systemctl enable --now sshd)?"
}

# Runs on the VM. Replaces the previous copy, stopping it first if it still runs.
$install = 'set -e; systemctl --user stop scrinium-desktop.service 2>/dev/null || true; ' +
  'rm -rf "$HOME/scrinium"; mkdir -p "$HOME/scrinium"; ' +
  'tar -xzf "$HOME/scrinium-desktop.tar.gz" -C "$HOME/scrinium"; rm "$HOME/scrinium-desktop.tar.gz"; ' +
  'chmod +x "$HOME/scrinium/Scrinium.Desktop"'

# systemd-run --user starts the app inside the user's desktop session, which supplies DISPLAY and
# WAYLAND_DISPLAY; an SSH shell has neither. --wait keeps this SSH session (and the tunnel) open until
# the app exits.
$launch = 'systemd-run --user --wait --collect --quiet --unit=scrinium-desktop "$HOME/scrinium/Scrinium.Desktop"'

if ($NoLaunch) {
  & ssh $target $install
  if ($LASTEXITCODE -ne 0) {
    Stop-WithError "Installing on the VM failed (ssh exited with $LASTEXITCODE)."
  }
  Write-Host '  PASS  copied. Tunnel open: start ~/scrinium/Scrinium.Desktop on the VM. Ctrl+C here closes the tunnel.'
  & ssh -N -o ExitOnForwardFailure=yes @forwards $target
  exit $LASTEXITCODE
}

Write-Host '  PASS  copied. Starting the app on the VM desktop; the tunnel stays open until it closes (Ctrl+C stops the wait).'
& ssh -o ExitOnForwardFailure=yes @forwards $target "$install; $launch"
$exitCode = $LASTEXITCODE
if ($exitCode -ne 0) {
  Stop-WithError "The app or the tunnel failed (ssh exited with $exitCode). Is $VmUser signed in to the VM's desktop, and is port 5233 or 8180 free there?"
}
exit 0