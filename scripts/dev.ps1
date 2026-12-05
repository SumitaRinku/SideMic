$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$frontendDir = Join-Path $repoRoot "src\frontend"
$appProj = Join-Path $repoRoot "src\SideMic.App\SideMic.App.csproj"

Write-Host "Starting Vite dev server in $frontendDir..." -ForegroundColor Cyan
$viteProc = Start-Process -FilePath "npm.cmd" -ArgumentList "run", "dev" -WorkingDirectory $frontendDir -PassThru -NoNewWindow

try {
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    $ready = $false
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($viteProc.HasExited) {
            throw "Vite dev server exited prematurely with code $($viteProc.ExitCode)."
        }

        $client = New-Object System.Net.Sockets.TcpClient
        try {
            $connectTask = $client.ConnectAsync("127.0.0.1", 5173)
            if ($connectTask.Wait(200) -and $client.Connected) {
                $ready = $true
                break
            }
        }
        catch {
            # Port not listening yet; keep polling until timeout.
        }
        finally {
            $client.Dispose()
        }

        Start-Sleep -Milliseconds 250
    }

    if (-not $ready) {
        throw "Timed out waiting for Vite dev server on http://127.0.0.1:5173."
    }

    Write-Host "Starting SideMic (.NET 10) connected to http://127.0.0.1:5173..." -ForegroundColor Green
    dotnet run --project $appProj -- --dev-url http://127.0.0.1:5173
}
finally {
    if ($viteProc -and -not $viteProc.HasExited) {
        & taskkill /PID $viteProc.Id /T /F 2>$null | Out-Null
        if ($LASTEXITCODE -ne 0) {
            Stop-Process -Id $viteProc.Id -Force -ErrorAction SilentlyContinue
        }
    }
}
