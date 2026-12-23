# Gets an access token for a dev user from the local Keycloak 'scrinium' realm.
#
# Usage:
#   .\docker\get-dev-token.ps1                      # user (from .env), prints token + claims
#   .\docker\get-dev-token.ps1 -User admin          # another realm user
#   $token = .\docker\get-dev-token.ps1 -Quiet      # token only, for scripts
#   $response = .\docker\get-dev-token.ps1 -Raw     # the whole token response (access_token, refresh_token, ...)
#
# Then: curl.exe -H "Authorization: Bearer $token" http://localhost:5233/...

[CmdletBinding()]
param(
  [string] $User,
  [string] $Password,
  [switch] $Quiet,
  [switch] $Raw
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\DevStack.ps1"

$config = Read-DotEnv
if (-not $User) { $User = $(if ($config.SCRINIUM_DEV_USER) { $config.SCRINIUM_DEV_USER } else { 'user' }) }
if (-not $Password) { $Password = $(if ($config.SCRINIUM_DEV_PASSWORD) { $config.SCRINIUM_DEV_PASSWORD } else { 'password' }) }

$tokenUrl = 'http://localhost:8180/realms/scrinium/protocol/openid-connect/token'
try {
  $response = Invoke-RestMethod -Method Post -Uri $tokenUrl -Body @{
    grant_type = 'password'
    client_id  = 'scrinium-dev'
    username   = $User
    password   = $Password
    scope      = 'openid'
  }
}
catch {
  throw "Could not get a token from $tokenUrl ($($_.Exception.Message)). Is the stack running (.\docker\up.ps1)?"
}

if ($Raw) {
  Write-Output $response
  return
}

if ($Quiet) {
  Write-Output $response.access_token
  return
}

# Decode the JWT payload (base64url) to show the claims the API reads (SEC-3).
$payload = $response.access_token.Split('.')[1].Replace('-', '+').Replace('_', '/')
switch ($payload.Length % 4) { 2 { $payload += '==' } 3 { $payload += '=' } }
$claims = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($payload)) | ConvertFrom-Json

Write-Host "Access token for '$User' (expires in $($response.expires_in)s):" -ForegroundColor Green
Write-Host $response.access_token
Write-Host ''
Write-Host 'Claims the API reads:' -ForegroundColor Cyan
Write-Host "  iss         $($claims.iss)"
Write-Host "  sub         $($claims.sub)   (with iss, names the user's principal; its id is the u_ token)"
Write-Host "  azp         $($claims.azp)"
Write-Host "  aud         $(@($claims.aud) -join ', ')"
Write-Host '  Groups are read from Keycloak''s admin API by the API (scrinium-membership client), not from the token.'
