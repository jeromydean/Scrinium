# End-to-end smoke test (E2E-1): upload a file through the API as a dev user (202, ARCH-3), wait for
# the processing worker to make its sheets and the Worker to index them, then check Solr's access filter, the page text (TEXT-1), the outbox and the search API
# (SEARCH-1, TEXT-1, SEARCH-2: one hit per bundle, file facts, snippets, filters).
#
# Prerequisites (each in its own terminal):
#   .\docker\up.ps1
#   dotnet run --project src\Scrinium.API --launch-profile http
#   dotnet run --project src\Scrinium.Worker
#   dotnet run --project src\Scrinium.Processing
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

# Sheets of one bundle that the given tokens may see, using the same bundle join as SolrQuery.
function Find-BundleSheets([string] $bundleId, [string[]] $tokens) {
  $accessFilter = '{!join from=bundle_id to=bundle_id}allowed_access_tokens:(' + (($tokens | ForEach-Object { ConvertTo-SolrPhrase $_ }) -join ' OR ') + ')'
  $query = @(
    'wt=json'
    'rows=100'
    'q=' + [Uri]::EscapeDataString('*:*')
    'fq=' + [Uri]::EscapeDataString('doc_type:sheet')
    'fq=' + [Uri]::EscapeDataString('bundle_id:' + (ConvertTo-SolrPhrase $bundleId))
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
Write-Check ($statusCode -eq '202') "Upload returns 202 Accepted (got $statusCode)"
if ($statusCode -ne '202') {
  Write-Host $body
  exit 1
}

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
Write-Check ($sheetCount -gt 0) 'The bundle has sheets in PostgreSQL'

# DOC-2: the bundle has a document number, and every sheet records the upload time and the uploader's subject.
$bundleSheets = Invoke-RestMethod -Uri "$ApiUrl/api/bundles/$bundleId/sheets" -Headers @{ Authorization = "Bearer $token" }
$documentNumber = $bundleSheets.documentNumber
Write-Host "Bundle $bundleId is document $documentNumber." -ForegroundColor Cyan
Write-Check (($documentNumber -is [long] -or $documentNumber -is [int]) -and $documentNumber -eq $accepted.documentNumber) "GET /api/bundles/{id}/sheets returns the documentNumber the upload was given (got '$documentNumber')"
Write-Check ($null -eq $bundleSheets.PSObject.Properties['name']) 'The bundle sheet list has no name'
$withUploadFacts = [int](Invoke-Psql "SELECT count(*) FROM ""Sheets"" WHERE ""BundleId"" = '$bundleId' AND ""UploadedAt"" IS NOT NULL AND ""UploadedBy"" = '$($claims.sub)';")
Write-Check ($withUploadFacts -eq $sheetCount) "Every sheet has UploadedAt and the token's subject as UploadedBy (got $withUploadFacts of $sheetCount)"

# 3. Wait for the Worker to drain the outbox and index every sheet.
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
do {
  $pending = [int](Invoke-Psql 'SELECT count(*) FROM "OutboxDeliveries" WHERE "ProcessedAt" IS NULL;')
  $visible = Find-BundleSheets $bundleId $tokens
  if ($pending -eq 0 -and $visible.Count -ge $sheetCount) { break }
  Start-Sleep -Seconds 2
} while ((Get-Date) -lt $deadline)

# 4. Checks
Write-Check ($visible.Count -eq $sheetCount) "Solr returns all $sheetCount sheet(s) of the bundle for the user's tokens (got $($visible.Count))"

$unrelated = Find-BundleSheets $bundleId @("user_e2e-unrelated-$runId")
Write-Check ($unrelated.Count -eq 0) "Solr returns nothing for an unrelated token (got $($unrelated.Count))"

Write-Check ($pending -eq 0) "The outbox has no unprocessed deliveries (got $pending)"

# MockDocumentSplitter's synthetic text holds the file name, and every sheet's document gets its page's text.
$withText = @($visible | Where-Object { "$(@($_.page_text)[0])".Contains($fileName) })
Write-Check ($visible.Count -gt 0 -and $withText.Count -eq $visible.Count) "Every Solr document of the bundle has a page_text containing the file name (got $($withText.Count) of $($visible.Count))"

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

# The run id is a word of every page's synthetic text and of the file name, so it finds this bundle and nothing else.
$search = Invoke-Search @(Format-Query $runId)
$runHits = @($search.hits)
Write-Check ($search.total -eq 1 -and $runHits.Count -eq 1) "GET /api/search?q=<run id> returns one hit for the $sheetCount-sheet bundle (got total $($search.total), $($runHits.Count) hit(s))"
$hit = $runHits | Select-Object -First 1
Write-Check ("$($hit.sheetId)" -eq $firstSheetId -and $hit.pageNumber -eq 1) "The hit is the bundle's first sheet (lowest page on a tie) (got $($hit.sheetId), page $($hit.pageNumber))"
Write-Check ("$($hit.bundleId)" -eq $bundleId -and $hit.documentNumber -eq $documentNumber) "The hit carries the bundle's documentNumber $documentNumber (got $($hit.documentNumber))"
Write-Check ($hit.fileName -eq $fileName -and $hit.contentType -eq 'application/pdf' -and $null -ne $hit.uploadedAt) "The hit carries fileName, contentType and uploadedAt (got '$($hit.fileName)', '$($hit.contentType)', '$($hit.uploadedAt)')"
$matched = @($hit.snippet | Where-Object { $_.match } | ForEach-Object { $_.text })
Write-Check ($matched.Count -ge 1 -and @($matched | Where-Object { $_ -ne $runId }).Count -eq 0) "The snippet's matched part is the run id (got '$($matched -join "', '")')"
Write-Check ($null -eq $hit.PSObject.Properties['rootName']) 'The hit has no rootName'

# "smoke" is only in the file name: the page text holds "...-smoke.pdf." as one token, so the file-name analyzer must split it.
Write-Check (Test-FindsBundle (Invoke-Search @((Format-Query 'smoke'), (Format-Param 'documentNumber' "$documentNumber")))) 'q=smoke finds the bundle (file name words)'
Write-Check (Test-FindsBundle (Invoke-Search @((Format-Query $runId), (Format-Param 'fileName' 'smoke')))) 'fileName=smoke keeps the bundle (file_name split by text_filename)'
Write-Check (Test-FindsBundle (Invoke-Search @((Format-Query $runId), (Format-Param 'fileName' 'PDF')))) 'fileName=PDF keeps the bundle (lowercased extension)'

# The document number as the whole query, and as a filter.
Write-Check (Test-FindsBundle (Invoke-Search @(Format-Query "$documentNumber"))) "q=$documentNumber finds the bundle by its document number"
Write-Check (Test-FindsBundle (Invoke-Search @(Format-Param 'documentNumber' "$documentNumber"))) "documentNumber=$documentNumber returns the bundle"

# Filters that keep the bundle, and filters that drop it (MockFileMetadataExtractor's synthetic metadata).
$today = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd')
$keeping = @(
  , @((Format-Param 'contentType' 'application/pdf'))
  , @((Format-Param 'fileMeta' 'synthetic=true'))
  , @((Format-Param 'author' 'synthetic'))
  , @((Format-Param 'uploadedFrom' $today))
  , @((Format-Param 'createdFrom' '2026-01-01'), (Format-Param 'createdTo' '2026-01-01'))
  , @((Format-Param 'uploadedBy' "$($claims.sub)"))
)
foreach ($filter in $keeping) {
  Write-Check (Test-FindsBundle (Invoke-Search (@(Format-Query $runId) + $filter))) "$($filter -join '&') keeps the bundle"
}
$dropping = @(
  , @((Format-Param 'uploadedTo' '2000-01-01'))
  , @((Format-Param 'fileMeta' 'synthetic=false'))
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

# Every Solr document of the bundle carries the bundle's number and the file name (SEARCH-2 copies them onto every sheet).
$numbered = @($visible | Where-Object { @($_.doc_number)[0] -eq $documentNumber -and "$(@($_.file_name)[0])" -eq $fileName })
Write-Check ($numbered.Count -eq $visible.Count) "Every Solr document of the bundle has doc_number and file_name (got $($numbered.Count) of $($visible.Count))"

# ARCH-2: the bundle's own Solr document holds the ACL; the sheet documents hold none.
$bundleDocQuery = 'wt=json&q=' + [Uri]::EscapeDataString('id:' + (ConvertTo-SolrPhrase "$bundleId!bundle"))
$bundleDocs = @((Invoke-RestMethod -Uri "$SolrCoreUrl/select?$bundleDocQuery").response.docs)
$bundleDoc = $bundleDocs | Select-Object -First 1
Write-Check ($bundleDocs.Count -eq 1 -and "$(@($bundleDoc.doc_type)[0])" -eq 'bundle' -and @($bundleDoc.allowed_access_tokens).Count -gt 0) "Solr has the bundle document $bundleId!bundle with its access tokens (got $($bundleDocs.Count))"
$withTokens = @($visible | Where-Object { $null -ne $_.PSObject.Properties['allowed_access_tokens'] })
Write-Check ($withTokens.Count -eq 0) "No sheet document of the bundle carries access tokens (got $($withTokens.Count))"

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