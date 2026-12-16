# Stops the local dev stack.
#
# Usage:
#   .\docker\down.ps1            # stop and remove containers; data is kept
#   .\docker\down.ps1 -Volumes   # also delete all data (databases, index, blobs, Keycloak)

[CmdletBinding()]
param(
  [switch] $Volumes
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\DevStack.ps1"

if ($Volumes) {
  Invoke-Compose 'down', '--volumes'
  Write-Host 'Stack stopped and all data volumes deleted.' -ForegroundColor Yellow
}
else {
  Invoke-Compose 'down'
  Write-Host 'Stack stopped. Data volumes kept (use -Volumes to delete them).' -ForegroundColor Green
}
