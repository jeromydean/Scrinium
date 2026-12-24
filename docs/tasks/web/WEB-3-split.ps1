# WEB-3: moves the app from src/Scrinium.Desktop into the new library src/Scrinium.UI and renames its namespaces.
# Run once from the repo root, after WEB-1 and WEB-2. Files added to Scrinium.Desktop since
# the spec was written move too: everything moves except what is listed in $stays.
$ErrorActionPreference = 'Stop'
$stays = @(
  'Program.cs', 'app.manifest', 'appsettings.json', 'Scrinium.Desktop.csproj',
  'Authentication/WebViewSignInFlow.cs', 'Viewer/NativePageSurface.cs', 'Viewer/NativePageSurfaceFactory.cs'
)

$root = (Get-Location).Path
$old = Join-Path $root 'src/Scrinium.Desktop'
$new = Join-Path $root 'src/Scrinium.UI'
if (-not (Test-Path $old) -or (Test-Path $new)) { throw 'Run this from the repo root, once.' }

$files = Get-ChildItem $old -Recurse -File | ForEach-Object { [IO.Path]::GetRelativePath($old, $_.FullName).Replace('\', '/') } |
  Where-Object { $_ -notmatch '^(bin|obj)/' -and $stays -notcontains $_ }
foreach ($relative in $files) {
  $target = Join-Path $new $relative
  New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
  Move-Item -LiteralPath (Join-Path $old $relative) -Destination $target
}

# Reads and writes text without changing its byte order mark or line ends.
function Edit-Text([string] $path, [scriptblock] $change) {
  $bytes = [IO.File]::ReadAllBytes($path)
  $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
  $text = [Text.UTF8Encoding]::new($false).GetString($bytes, $(if ($bom) { 3 } else { 0 }), $bytes.Length - $(if ($bom) { 3 } else { 0 }))
  $changed = & $change $text
  if ($changed -cne $text) { [IO.File]::WriteAllText($path, $changed, [Text.UTF8Encoding]::new($bom)) }
}

# The namespaces and resource addresses that moved. Scrinium.Desktop itself stays for the head, its Authentication, the
# live check (Scrinium.Desktop.LiveCheck) and the tests (Scrinium.Desktop.Tests).
$moved = @(Get-ChildItem $new -Directory | Where-Object Name -NotIn 'Assets', 'Styles' | ForEach-Object Name) -join '|'
$inUi = Get-ChildItem $new -Recurse -File -Include *.cs, *.axaml
foreach ($file in $inUi) {
  Edit-Text $file.FullName { param($t) $t -creplace '\bScrinium\.Desktop(?!\.(Tests|LiveCheck|Concept)\b)', 'Scrinium.UI' }
}
$users = @(Get-ChildItem $old, (Join-Path $root 'src/Scrinium.Desktop.LiveCheck'), (Join-Path $root 'tests/Scrinium.Desktop.Tests'), (Join-Path $root 'tests/Scrinium.Desktop.LiveCheck.Tests') -Recurse -File -Include *.cs |
  Where-Object FullName -NotMatch '[\\/](bin|obj)[\\/]')
foreach ($file in $users) {
  Edit-Text $file.FullName {
    param($t)
    $t = $t -creplace "\bScrinium\.Desktop\.($moved)\b", 'Scrinium.UI.$1'
    $t -creplace '(?m)^namespace Scrinium\.UI\.', 'namespace Scrinium.Desktop.' -creplace 'avares://Scrinium\.Desktop/', 'avares://Scrinium.UI/'
  }
}

# The head, the live check and the tests now reach some types through another namespace; dotnet format sorts these.
function Add-Using([string] $path, [string] $namespace) {
  Edit-Text (Join-Path $root $path) {
    param($t)
    if ($t -match "(?m)^using $([regex]::Escape($namespace));") { return $t }
    $end = if ($t.Contains("`r`n")) { "`r`n" } else { "`n" }
    "using $namespace;$end$t"
  }
}
Add-Using 'src/Scrinium.Desktop/Program.cs' 'Scrinium.Desktop.Viewer'
Add-Using 'src/Scrinium.Desktop/Program.cs' 'Scrinium.UI'
Add-Using 'src/Scrinium.Desktop/Viewer/NativePageSurface.cs' 'Scrinium.UI.Viewer'
Add-Using 'src/Scrinium.Desktop/Viewer/NativePageSurfaceFactory.cs' 'Scrinium.UI.Viewer'
Add-Using 'src/Scrinium.Desktop.LiveCheck/LiveCheckApp.cs' 'Scrinium.UI'
Add-Using 'src/Scrinium.Desktop.LiveCheck/Program.cs' 'Scrinium.Desktop.Viewer'
Add-Using 'src/Scrinium.Desktop.LiveCheck/Program.cs' 'Scrinium.UI'
Add-Using 'tests/Scrinium.Desktop.Tests/TestAppBuilder.cs' 'Scrinium.UI'
Add-Using 'tests/Scrinium.Desktop.Tests/MainWindowTests.Preferences.cs' 'Scrinium.UI'
Add-Using 'tests/Scrinium.Desktop.Tests/Viewer/PdfPageViewTests.cs' 'Scrinium.Desktop.Viewer'

[IO.File]::WriteAllText((Join-Path $new 'Scrinium.UI.csproj'), @'
<Project Sdk="Microsoft.NET.Sdk">

  <!-- The whole Avalonia app, for the desktop (Scrinium.Desktop) and the browser (Scrinium.Browser). Nothing here may need
       a native window or a file system: that belongs to the heads. -->
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <AvaloniaUseCompiledBindingsByDefault>true</AvaloniaUseCompiledBindingsByDefault>
  </PropertyGroup>

  <ItemGroup>
    <AvaloniaResource Include="Assets\**" />
  </ItemGroup>

  <ItemGroup>
    <!-- The page viewer (UI-3): viewer.html, viewer.js and the bundled pdf.js, next to the app. -->
    <None Update="Viewer\**" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\Scrinium.Client\Scrinium.Client.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Avalonia" Version="12.2.2" />
    <PackageReference Include="Avalonia.Themes.Fluent" Version="12.2.2" />
    <PackageReference Include="Dock.Avalonia" Version="12.2.0" />
    <PackageReference Include="Dock.Avalonia.Themes.Fluent" Version="12.2.0" />
    <PackageReference Include="Dock.Model.Mvvm" Version="12.2.0" />
    <PackageReference Include="LiveChartsCore.SkiaSharpView.Avalonia" Version="2.2.0" />
    <PackageReference Include="Material.Icons.Avalonia" Version="3.0.2" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.*" />
    <PackageReference Include="Microsoft.Extensions.Http" Version="10.*" />
    <PackageReference Include="SkiaSharp.HarfBuzz" Version="3.119.4" />
  </ItemGroup>

  <!-- Third-party license and notice texts ship with the binaries (third-party/README.md). -->
  <ItemGroup>
    <None Include="..\..\third-party\**" LinkBase="third-party" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>

</Project>

'@)
[IO.File]::WriteAllText((Join-Path $old 'Scrinium.Desktop.csproj'), @'
<Project Sdk="Microsoft.NET.Sdk">

  <!-- The desktop head: the entry point and what needs a native window. The app itself is Scrinium.UI. -->
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <!-- Windows 10/11 compatibility; WebView2's native host needs it (UI-4 sign-in dialog). -->
    <ApplicationManifest>app.manifest</ApplicationManifest>
    <!-- The exe's icon (UI-12), made from assets/logo_square.png. -->
    <ApplicationIcon>..\Scrinium.UI\Assets\scrinium.ico</ApplicationIcon>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\Scrinium.UI\Scrinium.UI.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Avalonia.Controls.WebView" Version="12.1.2" />
    <PackageReference Include="Avalonia.Desktop" Version="12.2.2" />
  </ItemGroup>

  <!-- The client's settings (ClientConfiguration); the command line overrides them. -->
  <ItemGroup>
    <None Update="appsettings.json" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>

</Project>

'@)
Edit-Text (Join-Path $root 'design/Scrinium.Desktop.Concept/Scrinium.Desktop.Concept.csproj') { param($t) $t.Replace('src\Scrinium.Desktop\Assets', 'src\Scrinium.UI\Assets') }
dotnet sln add src/Scrinium.UI | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Adding src/Scrinium.UI to the solution failed.' }
dotnet add tests/Scrinium.Desktop.Tests reference src/Scrinium.UI | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Adding the test project''s reference failed.' }
Write-Host 'Moved. Now run dotnet format, build and test, and update the documents docs/tasks/WEB-3.md lists.'
