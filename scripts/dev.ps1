$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$frontendDir = Join-Path $repoRoot "src\frontend"
$appProj = Join-Path $repoRoot "src\VoxDeck.App\VoxDeck.App.csproj"

Write-Host "Starting Vite dev server in $frontendDir..." -ForegroundColor Cyan
$viteProc = Start-Process -FilePath "npm.cmd" -ArgumentList "run", "dev" -WorkingDirectory $frontendDir -PassThru -NoNewWindow

try {
    Start-Sleep -Seconds 2
    Write-Host "Starting VoxDeck (.NET 10) connected to http://localhost:5173..." -ForegroundColor Green
    dotnet run --project $appProj -- --dev-url http://localhost:5173
}
finally {
    if ($viteProc -and -not $viteProc.HasExited) {
        Stop-Process -Id $viteProc.Id -Force -ErrorAction SilentlyContinue
    }
}
