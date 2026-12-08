<#
  Builds Theme Exchange and publishes it as a GitHub release, from this PC.
  The app's built-in updater reads these releases: it looks for ThemeExchange-win-x64.exe / ThemeExchange-win-arm64.exe
  and checks each download against its SHA-256 (GitHub's own, or the .sha256 file next to it).

  .\scripts\release.ps1 1.2.0            # tests, builds, tags v1.2.0, publishes the release
  .\scripts\release.ps1 1.2.0 -Draft     # the same, as a draft to look over first
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [switch]$Draft
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.0" }
$tag = "v$Version"
if (git status --porcelain) { throw "Commit your changes first: the release is built from what is committed." }

dotnet test WTE.Tests -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests failed." }

$dist = Join-Path $root "dist"
Remove-Item $dist -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory $dist | Out-Null
foreach ($rid in "win-x64", "win-arm64") {
    $out = Join-Path $root "out\$rid"
    dotnet publish WTE.App -c Release -r $rid --self-contained `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none -p:Version=$Version -o $out
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $rid." }
    $exe = Join-Path $dist "ThemeExchange-$rid.exe"
    Copy-Item (Join-Path $out "ThemeExchange.exe") $exe
    $hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  ThemeExchange-$rid.exe" | Set-Content -NoNewline "$exe.sha256"
    Write-Host "$rid  $hash"
}

git tag $tag
git push origin $tag
$ghArgs = @($tag) + (Get-ChildItem $dist).FullName + @("--title", "Theme Exchange $tag", "--generate-notes")
if ($Draft) { $ghArgs += "--draft" }
gh release create @ghArgs
if ($LASTEXITCODE -ne 0) { throw "Publishing the release failed." }
Remove-Item (Join-Path $root "out") -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "Released $tag"
