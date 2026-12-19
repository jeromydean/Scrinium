# End-to-end smoke test (E2E-1): upload a file through the API as a dev user, wait for the Worker
# to index it, then check Solr's access filter, the page text (TEXT-1), the outbox and the search API
# (SEARCH-1, TEXT-1).
#
# Prerequisites (each in its own terminal):
#   .\docker\up.ps1
#   dotnet run --project src\Scrinium.API --launch-profile http
#   dotnet run --project src\Scrinium.Worker
#
# Usage:
#   .\docker\e2e-smoke.ps1                         # devuser, API on http://localhost:5233
#   .\docker\e2e-smoke.ps1 -ApiUrl http://localhost:5000 -User devadmin
#
# Exits 0 when every check passes, 1 otherwise.

[CmdletBinding()]
param(
  [string] $ApiUrl = 'http://localhost:5233',
  [string] $SolrCoreUrl = 'http://localhost:8983/solr/scrinium',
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

# Same mapping as AccessTokens.FromClaims: sub -> user_, role -> role_, department -> dept_.
function Get-AccessTokens($claims) {
  $tokens = [System.Collections.Generic.List[string]]::new()
  $tokens.Add("user_$($claims.sub)")
  foreach ($role in @($claims.role)) { if ($role) { $tokens.Add("role_$role") } }
  foreach ($dept in @($claims.department)) { if ($dept) { $tokens.Add("dept_$dept") } }
  return $tokens
}

function ConvertTo-SolrPhrase([string] $value) {
  return '"' + $value.Replace('\', '\\').Replace('"', '\"') + '"'
}

# Sheets of one bundle that the given tokens may see, using the same root join as SolrQuery.
function Find-BundleSheets([string] $bundleId, [string[]] $tokens) {
  $accessFilter = '{!join from=id to=root_id}allowed_access_tokens:(' + (($tokens | ForEach-Object { ConvertTo-SolrPhrase $_ }) -join ' OR ') + ')'
  $query = @(
    'wt=json'
    'rows=100'
    'q=' + [Uri]::EscapeDataString('*:*')
    'fq=' + [Uri]::EscapeDataString('doc_type:sheet')
    'fq=' + [Uri]::EscapeDataString('root_id:' + (ConvertTo-SolrPhrase $bundleId))
    'fq=' + [Uri]::EscapeDataString($accessFilter)
  ) -join '&'
  try {
    $response = Invoke-RestMethod -Uri "$SolrCoreUrl/select?$query"
  }
  catch {
    # Schemaless Solr knows a field only after the first document has it: nothing is indexed yet.
    if ("$($_.ErrorDetails.Message)" -match 'undefined field') { return @() }
    throw
  }
  return @($response.response.docs)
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
$tokens = Get-AccessTokens $claims
Write-Host "User '$($claims.preferred_username)' has tokens: $($tokens -join ', ')" -ForegroundColor Cyan

# 2. Upload a unique PDF (unique content, so ingestion stores a new source file instead of reusing one).
$runId = [Guid]::NewGuid().ToString('N')
# The hyphen after the run id matters: Solr's tokenizer keeps "<id>.pdf" as one word when the id ends in a letter.
$fileName = "scrinium-e2e-$runId-smoke.pdf"
$pdfPath = Join-Path ([System.IO.Path]::GetTempPath()) $fileName
[System.IO.File]::WriteAllText($pdfPath, "%PDF-1.4`n% Scrinium E2E smoke test $runId`n%%EOF`n")
try {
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
Write-Check ($statusCode -eq '200') "Upload returns 200 (got $statusCode)"
if ($statusCode -ne '200') {
  Write-Host $body
  exit 1
}

# BundleId is an Identity record, serialized as { "value": "<guid>" }; accept a plain string too.
$bundle = ($body | ConvertFrom-Json).bundleId
$bundleId = [string]$(if ($bundle -is [string]) { $bundle } else { $bundle.value })
$sheetCount = [int](Invoke-Psql "SELECT count(*) FROM ""Sheets"" WHERE ""Id"" = '$bundleId' OR ""ParentSheetId"" = '$bundleId';")
Write-Host "Bundle $bundleId has $sheetCount sheet(s) in PostgreSQL." -ForegroundColor Cyan
Write-Check ($sheetCount -gt 0) 'The bundle has sheets in PostgreSQL'

# DOC-2: the bundle has a document number, and every sheet records the upload time and the uploader's subject.
$bundleSheets = Invoke-RestMethod -Uri "$ApiUrl/api/bundles/$bundleId/sheets" -Headers @{ Authorization = "Bearer $token" }
$documentNumber = $bundleSheets.documentNumber
Write-Host "Bundle $bundleId is document $documentNumber." -ForegroundColor Cyan
Write-Check ($documentNumber -is [long] -or $documentNumber -is [int]) "GET /api/bundles/{id}/sheets returns a documentNumber (got '$documentNumber')"
Write-Check ($null -eq $bundleSheets.PSObject.Properties['name']) 'The bundle sheet list has no name'
$withUploadFacts = [int](Invoke-Psql "SELECT count(*) FROM ""Sheets"" WHERE (""Id"" = '$bundleId' OR ""ParentSheetId"" = '$bundleId') AND ""UploadedAt"" IS NOT NULL AND ""UploadedBy"" = '$($claims.sub)';")
Write-Check ($withUploadFacts -eq $sheetCount) "Every sheet has UploadedAt and the token's subject as UploadedBy (got $withUploadFacts of $sheetCount)"

# 3. Wait for the Worker to drain the outbox and index every sheet.
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
do {
  $pending = [int](Invoke-Psql 'SELECT count(*) FROM "OutboxMessages" WHERE "ProcessedAt" IS NULL;')
  $visible = Find-BundleSheets $bundleId $tokens
  if ($pending -eq 0 -and $visible.Count -ge $sheetCount) { break }
  Start-Sleep -Seconds 2
} while ((Get-Date) -lt $deadline)

# 4. Checks
Write-Check ($visible.Count -eq $sheetCount) "Solr returns all $sheetCount sheet(s) of the bundle for the user's tokens (got $($visible.Count))"

$unrelated = Find-BundleSheets $bundleId @("user_e2e-unrelated-$runId")
Write-Check ($unrelated.Count -eq 0) "Solr returns nothing for an unrelated token (got $($unrelated.Count))"

Write-Check ($pending -eq 0) "The outbox has no unprocessed messages (got $pending)"

# MockDocumentSplitter's synthetic text holds the file name, and every sheet's document gets its page's text.
$withText = @($visible | Where-Object { "$(@($_.page_text)[0])".Contains($fileName) })
Write-Check ($visible.Count -gt 0 -and $withText.Count -eq $visible.Count) "Every Solr document of the bundle has a page_text containing the file name (got $($withText.Count) of $($visible.Count))"

# 5. Search API (SEARCH-1, TEXT-1): the run id is a word of the uploaded file name and of every page's
# synthetic text, so it finds every sheet of this bundle and nothing else.
$searchUri = "$ApiUrl/api/search?limit=100&q=" + [Uri]::EscapeDataString($runId)
$search = Invoke-RestMethod -Uri $searchUri -Headers @{ Authorization = "Bearer $token" }
$runHits = @($search.hits)
Write-Check ($search.total -eq $sheetCount) "GET /api/search?q=<run id> finds all $sheetCount sheet(s) of the bundle (got $($search.total))"
$rootHits = @($runHits | Where-Object { "$($_.sheetId)" -eq $bundleId -and $_.sequenceNumber -eq 0 })
Write-Check ($rootHits.Count -eq 1) "The hits include the uploaded bundle's root sheet (got $($rootHits.Count))"
$ownHits = @($runHits | Where-Object { "$($_.rootId)" -eq $bundleId -and $_.documentNumber -eq $documentNumber -and $null -eq $_.PSObject.Properties['rootName'] })
Write-Check ($ownHits.Count -eq $runHits.Count -and $runHits.Count -eq $sheetCount) "Every hit is in the bundle and carries the bundle's documentNumber, no rootName (got $($ownHits.Count) of $($runHits.Count))"

# A blank query lists every visible sheet; page through them (100 at a time) to find this bundle's.
$bundleHits = [System.Collections.Generic.List[object]]::new()
$offset = 0
do {
  $page = Invoke-RestMethod -Uri "$ApiUrl/api/search?limit=100&offset=$offset" -Headers @{ Authorization = "Bearer $token" }
  foreach ($hit in @($page.hits)) { if ("$($hit.rootId)" -eq $bundleId) { $bundleHits.Add($hit) } }
  $offset += 100
} while ($offset -lt $page.total -and $offset -le 10000)
$numberedChildren = @($bundleHits | Where-Object { $_.sequenceNumber -gt 0 -and $_.documentNumber -eq $documentNumber })
Write-Check ($bundleHits.Count -eq $sheetCount -and $numberedChildren.Count -eq ($sheetCount - 1)) "A blank search returns every sheet of the bundle, children with the bundle's documentNumber (got $($bundleHits.Count) sheet(s), $($numberedChildren.Count) numbered child(ren))"

$failed = [int](Invoke-Psql 'SELECT count(*) FROM "OutboxMessages" WHERE "ProcessedAt" IS NULL AND "LastError" IS NOT NULL;')
if ($failed -gt 0) {
  Write-Host "  $failed outbox message(s) have a LastError; is the Worker running?" -ForegroundColor Yellow
}

if ($failures -gt 0) {
  Write-Host "E2E smoke test FAILED ($failures check(s))." -ForegroundColor Red
  exit 1
}

Write-Host 'E2E smoke test passed.' -ForegroundColor Green
exit 0