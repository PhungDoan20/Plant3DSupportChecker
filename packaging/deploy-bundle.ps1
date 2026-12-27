param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [switch]$InstallToAppData,
    [switch]$CreateZip
)

$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$ProjectFile = Join-Path $RepoRoot "src\Plant3DSupportChecker\Plant3DSupportChecker.csproj"
$ManifestPath = Join-Path $PSScriptRoot "PackageContents.xml"
$DistDir = Join-Path $RepoRoot "dist"
$BundleDir = Join-Path $DistDir "Plant3DSupportChecker.bundle"

Write-Host "Building Plant3DSupportChecker ($Configuration) for net8.0-windows and net10.0-windows..."
dotnet build $ProjectFile -c $Configuration
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed." }

if (Test-Path $BundleDir) {
    Remove-Item $BundleDir -Recurse -Force
}

$Dir2026 = Join-Path $BundleDir "Contents\2026"
$Dir2027 = Join-Path $BundleDir "Contents\2027"
New-Item -ItemType Directory -Path $Dir2026 -Force | Out-Null
New-Item -ItemType Directory -Path $Dir2027 -Force | Out-Null

Copy-Item $ManifestPath $BundleDir -Force

$Out2026 = Join-Path $RepoRoot "src\Plant3DSupportChecker\bin\$Configuration\net8.0-windows"
$Out2027 = Join-Path $RepoRoot "src\Plant3DSupportChecker\bin\$Configuration\net10.0-windows"

foreach ($file in @("Plant3DSupportChecker.dll", "Plant3DSupportChecker.deps.json", "Plant3DSupportChecker.pdb")) {
    $src8 = Join-Path $Out2026 $file
    if (Test-Path $src8) { Copy-Item $src8 $Dir2026 -Force }

    $src10 = Join-Path $Out2027 $file
    if (Test-Path $src10) { Copy-Item $src10 $Dir2027 -Force }
}

Write-Host "Bundle created at: $BundleDir"

if ($CreateZip) {
    $ZipPath = Join-Path $DistDir "Plant3DSupportChecker.bundle.zip"
    if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
    Compress-Archive -Path $BundleDir -DestinationPath $ZipPath
    Write-Host "Bundle zip created at: $ZipPath"
}

if ($InstallToAppData) {
    $AppPlugins = Join-Path $env:APPDATA "Autodesk\ApplicationPlugins\Plant3DSupportChecker.bundle"
    if (Test-Path $AppPlugins) { Remove-Item $AppPlugins -Recurse -Force }
    Copy-Item $BundleDir $AppPlugins -Recurse -Force
    Write-Host "Installed bundle to: $AppPlugins"
}
