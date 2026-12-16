# Shared helpers for the local dev stack scripts (dot-source this file).
# Compatible with Windows PowerShell 5.1 and PowerShell 7.

# The repository root (the folder that contains docker-compose.yml).
$script:RepoRoot = Split-Path -Parent $PSScriptRoot

# podman compose prints a banner about its external compose provider on every call; hide it.
$env:PODMAN_COMPOSE_WARNING_LOGS = 'false'

function Get-ComposeCommand {
  # Prefer Podman when both are installed (matches the team's default setup).
  if (Get-Command podman -ErrorAction SilentlyContinue) {
    return @('podman', 'compose')
  }
  if (Get-Command docker -ErrorAction SilentlyContinue) {
    return @('docker', 'compose')
  }
  throw 'Neither Podman nor Docker was found in PATH. Install one of them and try again.'
}

function Invoke-Compose {
  # Pass compose arguments as one array: Invoke-Compose 'up', '-d'
  # (not as loose arguments, which PowerShell would match against -Debug, -Verbose, ...).
  param(
    [string[]] $ComposeArgs
  )

  $compose = Get-ComposeCommand
  Push-Location $script:RepoRoot
  try {
    & $compose[0] $compose[1] @ComposeArgs
    if ($LASTEXITCODE -ne 0) {
      throw "'$($compose -join ' ') $($ComposeArgs -join ' ')' failed with exit code $LASTEXITCODE."
    }
  }
  finally {
    Pop-Location
  }
}

function Initialize-DotEnv {
  # Creates .env from .env.example on first run. Returns the path to .env.
  $envFile = Join-Path $script:RepoRoot '.env'
  if (-not (Test-Path -LiteralPath $envFile)) {
    Copy-Item -LiteralPath (Join-Path $script:RepoRoot '.env.example') -Destination $envFile
    Write-Host 'Created .env from .env.example (dev-only defaults).' -ForegroundColor Yellow
  }
  return $envFile
}

function Read-DotEnv {
  # Parses KEY=VALUE lines from .env into a hashtable. Blank lines and # comments are skipped.
  $values = @{}
  $envFile = Join-Path $script:RepoRoot '.env'
  if (-not (Test-Path -LiteralPath $envFile)) {
    return $values
  }

  foreach ($line in Get-Content -LiteralPath $envFile) {
    $trimmed = $line.Trim()
    if ($trimmed -eq '' -or $trimmed.StartsWith('#')) { continue }
    $parts = $trimmed -split '=', 2
    if ($parts.Count -eq 2) {
      $values[$parts[0].Trim()] = $parts[1].Trim().Trim('"').Trim("'")
    }
  }
  return $values
}

function Test-PodmanMachineRunning {
  # On Windows/macOS Podman runs containers in a VM; give a clear hint when it is stopped.
  $compose = Get-ComposeCommand
  if ($compose[0] -ne 'podman') { return }

  & podman info *> $null
  if ($LASTEXITCODE -ne 0) {
    throw 'Podman cannot reach its machine. Start it with: podman machine start'
  }
}
