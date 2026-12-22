# Renders the UI revamp concept (design/Scrinium.Desktop.Concept) to PNGs in design/ui-revamp.
# Static mock-ups with synthetic data; needs no dev stack. Run from the repo root.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
dotnet build (Join-Path $root 'design/Scrinium.Desktop.Concept') --nologo -v q --tl:off
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet run --project (Join-Path $root 'design/Scrinium.Desktop.Concept') --no-build -- (Join-Path $root 'design/ui-revamp')
exit $LASTEXITCODE
