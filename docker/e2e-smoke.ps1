# End-to-end smoke test (E2E-1): upload a file through the API as a dev user (202, ARCH-3), wait for
# the processing worker to make its sheets and the Worker to index them, then check the search index's access filter (OpenSearch), the rendered pages (ING-1), rendering on request (RENDER-1), the outbox and the search API
# (SEARCH-1, TEXT-1, SEARCH-2: one hit per bundle, file facts, snippets, filters).
#
# Prerequisites (each in its own terminal):
#   .\docker\up.ps1
#   dotnet run --project src\Scrinium.API --launch-profile http
#   dotnet run --project src\Scrinium.Worker
#   dotnet run --project src\Scrinium.Processing
#
# Usage:
#   .\docker\e2e-smoke.ps1                         # user, API on http://localhost:5233
#   .\docker\e2e-smoke.ps1 -ApiUrl http://localhost:5000 -User admin
#
# Exits 0 when every check passes, 1 otherwise.

[CmdletBinding()]
param(
  [string] $ApiUrl = 'http://localhost:5233',
  [string] $OpenSearchIndexUrl = 'http://localhost:9200/scrinium',
  [string] $FilerUrl = 'http://localhost:8888',
  [string] $User,
  [int] $TimeoutSeconds = 60
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\DevStack.ps1"

$config = Read-DotEnv
$failures = 0

function Write-Check([bool] $passed, [string] $message) {
  if ($passed) {
    Write-Host "  PASS  $message" -ForegroundColor Green
  }
  else {
    Write-Host "  FAIL  $message" -ForegroundColor Red
    $script:failures++
  }
}

function Get-JwtClaims([string] $jwt) {
  $payload = $jwt.Split('.')[1].Replace('-', '+').Replace('_', '/')
  switch ($payload.Length % 4) { 2 { $payload += '==' } 3 { $payload += '=' } }
  return [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($payload)) | ConvertFrom-Json
}

# The caller's internal tokens, as the API resolves them (SEC-3): the user's principal (found by issuer and
# subject) as u_<id>, then g_<id> for each group in its memberships. Roles never reach an ACL, so they are left out.
function Get-AccessTokens($claims) {
  $principalId = Invoke-Psql "SELECT ""Id"" FROM ""Principals"" WHERE ""Kind"" = 'User' AND ""Issuer"" = '$($claims.iss)' AND ""ExternalId"" = '$($claims.sub)';"
  if (-not $principalId) {
    throw "No principal for '$($claims.preferred_username)': the API creates it on the first signed-in request."
  }
  $tokens = [System.Collections.Generic.List[string]]::new()
  $tokens.Add('u_' + $principalId.Replace('-', ''))
  $groups = Invoke-Psql "SELECT replace(""GroupId""::text, '-', '') FROM ""Memberships"" WHERE ""PrincipalId"" = '$principalId' ORDER BY 1;"
  foreach ($group in ($groups -split "`r?`n")) { if ($group) { $tokens.Add("g_$group") } }
  return [pscustomobject]@{ PrincipalId = $principalId; Tokens = $tokens }
}

# Sheet documents of one bundle that the given tokens may see, with the same access filter as
# OpenSearchSearchService (a terms filter on each sheet's access_tokens), routed to the bundle's shard.
function Find-BundleSheets([string] $bundleId, [string[]] $tokens) {
  $body = @{
    size  = 100
    query = @{
      bool = @{
        filter = @(
          @{ term = @{ bundle_id = $bundleId } }
          @{ terms = @{ access_tokens = @($tokens) } }
        )
      }
    }
  } | ConvertTo-Json -Depth 10
  $url = "$OpenSearchIndexUrl/_search?routing=" + [Uri]::EscapeDataString($bundleId)
  try {
    $response = Invoke-RestMethod -Method Post -Uri $url -ContentType 'application/json' -Body $body
  }
  catch {
    # The Worker creates the index on start: before that there is nothing to find.
    if ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 404) { return @() }
    throw
  }
  return @($response.hits.hits | ForEach-Object { $_._source })
}

function Invoke-Psql([string] $sql) {
  $engine = (Get-ComposeCommand)[0]
  $output = & $engine exec scrinium-postgres psql -U $config.POSTGRES_USER -d $config.POSTGRES_DB -t -A -c $sql
  if ($LASTEXITCODE -ne 0) {
    throw "psql failed: $output"
  }
  return ($output | Out-String).Trim()
}

# 1. Token
$token = if ($User) { & "$PSScriptRoot\get-dev-token.ps1" -User $User -Quiet } else { & "$PSScriptRoot\get-dev-token.ps1" -Quiet }
$claims = Get-JwtClaims $token

# 2. Upload a unique PDF (unique content, so ingestion stores a new source file instead of reusing one).
$runId = [Guid]::NewGuid().ToString('N')
# The hyphen after the run id matters: the file name analyzer splits at it, so the run id is a word of its own.
$fileName = "scrinium-e2e-$runId-smoke.pdf"
$pdfPath = Join-Path ([System.IO.Path]::GetTempPath()) $fileName
try {
  # ING-1: the processing worker renders real pages, so the upload is a valid 3-page synthetic PDF that names the run.
  & dotnet run --project (Join-Path $PSScriptRoot '..\src\Scrinium.DocumentGenerator') --no-build -- sample-pdf $pdfPath $runId
  if ($LASTEXITCODE -ne 0) {
    throw "Writing the sample PDF failed (exit $LASTEXITCODE). Build the solution first: dotnet build"
  }
  $uploadOutput = & curl.exe -sS -w "`n%{http_code}" -H "Authorization: Bearer $token" -F "file=@$pdfPath;type=application/pdf" "$ApiUrl/api/documents/upload"
  if ($LASTEXITCODE -ne 0) {
    throw "Upload request failed (curl exit $LASTEXITCODE). Is the API running at $ApiUrl?"
  }
}
finally {
  Remove-Item -LiteralPath $pdfPath -ErrorAction SilentlyContinue
}

$statusCode = $uploadOutput[-1]
$body = ($uploadOutput[0..($uploadOutput.Count - 2)] -join "`n")
Write-Check ($statusCode -eq '202') "Upload returns 202 Accepted (got $statusCode)"
if ($statusCode -ne '202') {
  Write-Host $body
  exit 1
}

# The upload was the user's first signed-in request of the run, so the principal and memberships exist now.
$caller = Get-AccessTokens $claims
$principalId = $caller.PrincipalId
$tokens = $caller.Tokens
Write-Host "User '$($claims.preferred_username)' is principal $principalId with tokens: $($tokens -join ', ')" -ForegroundColor Cyan

$accepted = $body | ConvertFrom-Json
$bundleId = [string]$accepted.bundleId
$jobId = [string]$accepted.jobId
Write-Check ($jobId -match '^[0-9a-f-]{36}$' -and $accepted.documentNumber -gt 0) "The 202 body has a jobId and a documentNumber (got '$jobId', '$($accepted.documentNumber)')"

# ARCH-3: the processing worker turns the upload into sheets; the status endpoint says when it is done.
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
do {
  $uploadStatus = Invoke-RestMethod -Uri "$ApiUrl/api/documents/uploads/$jobId" -Headers @{ Authorization = "Bearer $token" }
  if ($uploadStatus.state -ne 'Processing') { break }
  Start-Sleep -Seconds 1
} while ((Get-Date) -lt $deadline)
Write-Check ($uploadStatus.state -eq 'Ready') "GET /api/documents/uploads/{jobId} reaches Ready (got '$($uploadStatus.state)' $($uploadStatus.error))"
if ($uploadStatus.state -ne 'Ready') {
  Write-Host 'Is the processing worker running? dotnet run --project src\Scrinium.Processing'
  exit 1
}
$sheetCount = [int](Invoke-Psql "SELECT count(*) FROM ""Sheets"" WHERE ""BundleId"" = '$bundleId';")
$firstSheetId = Invoke-Psql "SELECT ""Id"" FROM ""Sheets"" WHERE ""BundleId"" = '$bundleId' ORDER BY ""Position"" LIMIT 1;"
Write-Host "Bundle $bundleId has $sheetCount sheet(s) in PostgreSQL." -ForegroundColor Cyan
Write-Check ($sheetCount -eq 3) "The 3-page PDF became 3 sheets in PostgreSQL (got $sheetCount)"

# DOC-2: the bundle has a document number, and every sheet records the upload time and the uploader's subject.
$bundleSheets = Invoke-RestMethod -Uri "$ApiUrl/api/bundles/$bundleId/sheets" -Headers @{ Authorization = "Bearer $token" }
$documentNumber = $bundleSheets.documentNumber
Write-Host "Bundle $bundleId is document $documentNumber." -ForegroundColor Cyan
Write-Check (($documentNumber -is [long] -or $documentNumber -is [int]) -and $documentNumber -eq $accepted.documentNumber) "GET /api/bundles/{id}/sheets returns the documentNumber the upload was given (got '$documentNumber')"
Write-Check ($null -eq $bundleSheets.PSObject.Properties['name']) 'The bundle sheet list has no name'
$withUploadFacts = [int](Invoke-Psql "SELECT count(*) FROM ""Sheets"" WHERE ""BundleId"" = '$bundleId' AND ""UploadedAt"" IS NOT NULL AND ""UploadedBy"" = '$principalId';")
Write-Check ($withUploadFacts -eq $sheetCount) "Every sheet has UploadedAt and the user's principal as UploadedBy (got $withUploadFacts of $sheetCount)"

# 3. Wait for the Worker to drain the outbox and index every sheet.
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
do {
  $pending = [int](Invoke-Psql 'SELECT count(*) FROM "OutboxDeliveries" WHERE "ProcessedAt" IS NULL;')
  $visible = Find-BundleSheets $bundleId $tokens
  if ($pending -eq 0 -and $visible.Count -ge $sheetCount) { break }
  Start-Sleep -Seconds 2
} while ((Get-Date) -lt $deadline)

# 4. Checks
Write-Check ($visible.Count -eq $sheetCount) "OpenSearch returns all $sheetCount sheet(s) of the bundle for the user's tokens (got $($visible.Count))"

$unrelated = Find-BundleSheets $bundleId @("user_e2e-unrelated-$runId")
Write-Check ($unrelated.Count -eq 0) "OpenSearch returns nothing for an unrelated token (got $($unrelated.Count))"

Write-Check ($pending -eq 0) "The outbox has no unprocessed deliveries (got $pending)"

# ING-1: every page has a real JPEG thumbnail and a one-page PDF.
function Get-Rendition([string] $sheetId, [string] $kind, [string] $outFile) {
  $code = & curl.exe -sS -o $outFile -w '%{http_code}' -H "Authorization: Bearer $token" "$ApiUrl/api/sheets/$sheetId/renditions/$kind"
  return "$code"
}

function Read-Bytes([string] $path) {
  if (Test-Path -LiteralPath $path) { return [System.IO.File]::ReadAllBytes($path) }
  return [byte[]]@()
}

$renditionPath = Join-Path ([System.IO.Path]::GetTempPath()) "scrinium-e2e-$runId-rendition"
try {
  $code = Get-Rendition $firstSheetId 'thumbnail' $renditionPath
  $bytes = Read-Bytes $renditionPath
  Write-Check ($code -eq '200' -and $bytes.Length -gt 3 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xD8) "The first sheet's thumbnail is a JPEG (got $code, $($bytes.Length) bytes)"
  $code = Get-Rendition $firstSheetId 'page' $renditionPath
  $pageText = [System.Text.Encoding]::ASCII.GetString((Read-Bytes $renditionPath))
  Write-Check ($code -eq '200' -and $pageText.StartsWith('%PDF') -and $pageText.Contains('/Count 1')) "The first sheet's page is a one-page PDF (got $code)"

  # RENDER-1: a missing rendition is rendered on request. Delete the first sheet's thumbnail blob
  # through the filer, where the bucket is /buckets/scrinium (key from RenditionKeys:
  # files/<last two hex digits of the id>/<source file id, no hyphens>/<index>/thumbnail); the API
  # answers 503 with Retry-After while the processing worker renders it again, then 200.
  $thumbnailKey = Invoke-Psql "SELECT 'files/' || right(n, 2) || '/' || n || '/' || ""SourceIndex"" || '/thumbnail' FROM (SELECT replace(""SourceFileId""::text, '-', '') AS n, ""SourceIndex"" FROM ""Sheets"" WHERE ""Id"" = '$firstSheetId') AS sheet;"
  & curl.exe -sS -o NUL -X DELETE "$FilerUrl/buckets/scrinium/$thumbnailKey"
  $headerPath = "$renditionPath-headers"
  $code = & curl.exe -sS -o $renditionPath -D $headerPath -w '%{http_code}' -H "Authorization: Bearer $token" "$ApiUrl/api/sheets/$firstSheetId/renditions/thumbnail"
  $headers = if (Test-Path -LiteralPath $headerPath) { Get-Content -LiteralPath $headerPath -Raw } else { '' }
  Remove-Item -LiteralPath $headerPath -ErrorAction SilentlyContinue
  Write-Check ("$code" -eq '503' -and $headers -match '(?im)^Retry-After:\s*\d+') "A deleted thumbnail answers 503 with Retry-After while it is rendered (got $code)"
  $renderDeadline = (Get-Date).AddSeconds(30)
  do {
    Start-Sleep -Seconds 1
    $code = Get-Rendition $firstSheetId 'thumbnail' $renditionPath
  } while ($code -ne '200' -and (Get-Date) -lt $renderDeadline)
  $bytes = Read-Bytes $renditionPath
  Write-Check ($code -eq '200' -and $bytes.Length -gt 3 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xD8) "The processing worker rendered the thumbnail again within 30 s (got $code, $($bytes.Length) bytes)"
}
finally {
  Remove-Item -LiteralPath $renditionPath -ErrorAction SilentlyContinue
}

# 5. Search API (SEARCH-1, TEXT-1, SEARCH-2): one hit per bundle, file facts, snippets, filters.
$authHeaders = @{ Authorization = "Bearer $token" }

function Invoke-Search([string[]] $parameters) {
  $query = ($parameters + 'limit=100') -join '&'
  return Invoke-RestMethod -Uri "$ApiUrl/api/search?$query" -Headers $authHeaders
}

function Get-SearchStatus([string[]] $parameters) {
  $query = ($parameters + 'limit=100') -join '&'
  try {
    Invoke-RestMethod -Uri "$ApiUrl/api/search?$query" -Headers $authHeaders | Out-Null
    return 200
  }
  catch {
    return [int]$_.Exception.Response.StatusCode
  }
}

function Test-FindsBundle($result) {
  return @($result.hits | Where-Object { "$($_.bundleId)" -eq $bundleId }).Count -eq 1
}

function Format-Query([string] $value) { return 'q=' + [Uri]::EscapeDataString($value) }
function Format-Param([string] $name, [string] $value) { return $name + '=' + [Uri]::EscapeDataString($value) }

# The run id is a word of the file name and of every page's text (read by Tika, ING-5), so it finds this bundle and nothing else.
$search = Invoke-Search @(Format-Query $runId)
$runHits = @($search.hits)
Write-Check ($search.total -eq 1 -and $runHits.Count -eq 1) "GET /api/search?q=<run id> returns one hit for the $sheetCount-sheet bundle (got total $($search.total), $($runHits.Count) hit(s))"
$hit = $runHits | Select-Object -First 1
Write-Check ("$($hit.sheetId)" -eq $firstSheetId -and $hit.pageNumber -eq 1) "The hit is the bundle's first sheet (lowest page on a tie) (got $($hit.sheetId), page $($hit.pageNumber))"
Write-Check ("$($hit.bundleId)" -eq $bundleId -and $hit.documentNumber -eq $documentNumber) "The hit carries the bundle's documentNumber $documentNumber (got $($hit.documentNumber))"
Write-Check ($hit.fileName -eq $fileName -and $hit.contentType -eq 'application/pdf' -and $null -ne $hit.uploadedAt) "The hit carries fileName, contentType and uploadedAt (got '$($hit.fileName)', '$($hit.contentType)', '$($hit.uploadedAt)')"
# ING-5: Tika reads each page's text layer, so the hit has a page_text snippet with the run id highlighted.
$snippetParts = @($hit.snippet | Where-Object { $null -ne $_ })
$matchedRunId = @($snippetParts | Where-Object { $_.match -and "$($_.text)" -like "*$runId*" }).Count -gt 0
Write-Check $matchedRunId "The hit's snippet highlights the run id from page 1's text (got $($snippetParts.Count) part(s))"
Write-Check ($null -eq $hit.PSObject.Properties['rootName']) 'The hit has no rootName'

# "smoke" is only in the file name, which the file-name analyzer must split.
Write-Check (Test-FindsBundle (Invoke-Search @((Format-Query 'smoke'), (Format-Param 'documentNumber' "$documentNumber")))) 'q=smoke finds the bundle (file name words)'
Write-Check (Test-FindsBundle (Invoke-Search @((Format-Query $runId), (Format-Param 'fileName' 'smoke')))) 'fileName=smoke keeps the bundle (file_name split by text_filename)'
Write-Check (Test-FindsBundle (Invoke-Search @((Format-Query $runId), (Format-Param 'fileName' 'PDF')))) 'fileName=PDF keeps the bundle (lowercased extension)'

# The document number as the whole query, and as a filter.
Write-Check (Test-FindsBundle (Invoke-Search @(Format-Query "$documentNumber"))) "q=$documentNumber finds the bundle by its document number"
Write-Check (Test-FindsBundle (Invoke-Search @(Format-Param 'documentNumber' "$documentNumber"))) "documentNumber=$documentNumber returns the bundle"

# Filters that keep the bundle, and filters that drop it (the metadata Tika reads from the sample PDF, ING-5:
# PDF facts and the page count, but no author and no creation date).
$today = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd')
$keeping = @(
  , @((Format-Param 'contentType' 'application/pdf'))
  , @((Format-Param 'fileMeta' 'pdf.encrypted=false'))
  , @((Format-Param 'fileMeta' 'xmptpg.npages=3'))
  , @((Format-Param 'uploadedFrom' $today))
  , @((Format-Param 'uploadedBy' "$principalId"))
)
foreach ($filter in $keeping) {
  Write-Check (Test-FindsBundle (Invoke-Search (@(Format-Query $runId) + $filter))) "$($filter -join '&') keeps the bundle"
}
$dropping = @(
  , @((Format-Param 'uploadedTo' '2000-01-01'))
  , @((Format-Param 'fileMeta' 'pdf.encrypted=true'))
  , @((Format-Param 'author' 'synthetic'))
  , @((Format-Param 'createdFrom' '2026-01-01'))
  , @((Format-Param 'contentType' 'image/png'))
)
foreach ($filter in $dropping) {
  $result = Invoke-Search (@(Format-Query $runId) + $filter)
  Write-Check ($result.total -eq 0) "$($filter -join '&') drops the bundle (got total $($result.total))"
}

$status = Get-SearchStatus @(Format-Param 'createdFrom' '2026-13-01')
Write-Check ($status -eq 400) "createdFrom=2026-13-01 returns 400 (got $status)"
$status = Get-SearchStatus @((Format-Param 'uploadedFrom' '2026-12-02'), (Format-Param 'uploadedTo' '2026-12-01'))
Write-Check ($status -eq 400) "uploadedFrom after uploadedTo returns 400 (got $status)"

# A blank query lists one hit per visible bundle, the first sheet for this one; page through them (100 at a time).
$bundleHits = [System.Collections.Generic.List[object]]::new()
$offset = 0
do {
  $page = Invoke-RestMethod -Uri "$ApiUrl/api/search?limit=100&offset=$offset" -Headers $authHeaders
  foreach ($blankHit in @($page.hits)) { if ("$($blankHit.bundleId)" -eq $bundleId) { $bundleHits.Add($blankHit) } }
  $offset += 100
} while ($offset -lt $page.total -and $offset -le 10000)
$firstOnly = @($bundleHits | Where-Object { "$($_.sheetId)" -eq $firstSheetId -and $_.documentNumber -eq $documentNumber })
Write-Check ($bundleHits.Count -eq 1 -and $firstOnly.Count -eq 1) "A blank search returns the bundle once, as its first sheet (got $($bundleHits.Count) hit(s))"

# Every sheet document of the bundle carries the bundle's number and the file name (SEARCH-2 copies them onto every sheet).
$numbered = @($visible | Where-Object { $_.doc_number -eq $documentNumber -and "$($_.file_name)" -eq $fileName })
Write-Check ($numbered.Count -eq $visible.Count) "Every sheet document of the bundle has doc_number and file_name (got $($numbered.Count) of $($visible.Count))"

# SEC-2 / SEARCH-14: each sheet document carries its bundle's read tokens; there is no bundle document.
$withTokens = @($visible | Where-Object { @($_.access_tokens).Count -gt 0 -and @($_.access_tokens) -contains $tokens[0] })
Write-Check ($withTokens.Count -eq $visible.Count) "Every sheet document of the bundle carries the bundle's tokens in access_tokens (got $($withTokens.Count) of $($visible.Count))"
$bundleDocQuery = @{ query = @{ term = @{ id = "$bundleId!bundle" } } } | ConvertTo-Json -Depth 5
$bundleDocs = (Invoke-RestMethod -Method Post -Uri "$OpenSearchIndexUrl/_count" -ContentType 'application/json' -Body $bundleDocQuery).count
Write-Check ($bundleDocs -eq 0) "The index has no bundle document $bundleId!bundle (got $bundleDocs)"

$failed = [int](Invoke-Psql 'SELECT count(*) FROM "OutboxDeliveries" WHERE "ProcessedAt" IS NULL AND "LastError" IS NOT NULL;')
if ($failed -gt 0) {
  Write-Host "  $failed outbox deliveries have a LastError; is the Worker running?" -ForegroundColor Yellow
}

if ($failures -gt 0) {
  Write-Host "E2E smoke test FAILED ($failures check(s))." -ForegroundColor Red
  exit 1
}

Write-Host 'E2E smoke test passed.' -ForegroundColor Green
exit 0