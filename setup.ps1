$ErrorActionPreference = "Stop"
Push-Location $PSScriptRoot
try {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw ".NET SDK was not found. Install the .NET 10 SDK, then rerun this script."
    }
    if (-not (Test-Path -LiteralPath ".\MonsterCore.sln")) {
        throw "MonsterCore.sln is missing. Restore the complete source project."
    }

    Write-Host "Building MonsterCore..." -ForegroundColor Cyan
    # Build restores packages automatically. Windows PowerShell does not
    # throw on a failing native command just because ErrorActionPreference is Stop.
    dotnet build .\MonsterCore.sln @args
    if ($LASTEXITCODE -ne 0) { throw "MonsterCore build failed (exit $LASTEXITCODE)." }
    Write-Host "Setup complete." -ForegroundColor Green
    Write-Host "Run from the solution folder: dotnet run --project .\MonsterCore.App"
}
finally { Pop-Location }
