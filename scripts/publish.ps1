$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$frontendDir = Join-Path $repoRoot "src\frontend"
$slnPath = Join-Path $repoRoot "SideMic.sln"
$appProj = Join-Path $repoRoot "src\SideMic.App\SideMic.App.csproj"
$distRoot = Join-Path $repoRoot "dist"
$publishDir = Join-Path $distRoot "SideMic-win-x64"
$zipPath = Join-Path $distRoot "SideMic-win-x64.zip"

Write-Host "[1/4] Building React frontend..." -ForegroundColor Cyan
Push-Location $frontendDir
try {
    npm run typecheck
    if ($LASTEXITCODE -ne 0) { throw "Frontend typecheck failed." }
    npm run build
    if ($LASTEXITCODE -ne 0) { throw "Frontend build failed." }
}
finally {
    Pop-Location
}

Write-Host "[2/4] Running unit tests..." -ForegroundColor Cyan
dotnet test $slnPath -c Release
if ($LASTEXITCODE -ne 0) { throw "dotnet test failed." }

Write-Host "[3/4] Publishing clean single-file Windows x64 build..." -ForegroundColor Cyan
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
New-Item -ItemType Directory -Path $distRoot -Force | Out-Null

dotnet publish $appProj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=None `
  -p:DebugSymbols=false `
  -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

Get-ChildItem $publishDir -Include "*.pdb","*.xml" -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue

Write-Host "[4/4] Creating portable ZIP package..." -ForegroundColor Cyan
Compress-Archive -Path "$publishDir\*" -DestinationPath $zipPath -Force

Write-Host "Done! Output:" -ForegroundColor Green
Write-Host "  Folder: $publishDir"
Write-Host "  Archive: $zipPath"
Get-ChildItem $publishDir | Format-Table Name, Length -AutoSize
