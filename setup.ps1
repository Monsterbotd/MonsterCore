$ErrorActionPreference = "Stop"

Write-Host "MonsterCore setup" -ForegroundColor Cyan

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET SDK was not found. Install the .NET 10 SDK, then rerun this script."
}

$version = dotnet --version
Write-Host "Found .NET SDK: $version"

if (-not (Test-Path ".\MonsterCore.sln")) {
    dotnet new sln -n MonsterCore --format sln
    dotnet sln .\MonsterCore.sln add .\MonsterCore.Shared\MonsterCore.Shared.csproj
    dotnet sln .\MonsterCore.sln add .\MonsterCore.Networking\MonsterCore.Networking.csproj
    dotnet sln .\MonsterCore.sln add .\MonsterCore.Core\MonsterCore.Core.csproj
    dotnet sln .\MonsterCore.sln add .\MonsterCore.TestClient\MonsterCore.TestClient.csproj
    dotnet sln .\MonsterCore.sln add .\MonsterCore.Tests\MonsterCore.Tests.csproj
    dotnet sln .\MonsterCore.sln add .\MonsterCore.App\MonsterCore.App.csproj
}

Write-Host "Restoring packages..." -ForegroundColor Cyan
dotnet restore .\MonsterCore.sln

Write-Host "Building..." -ForegroundColor Cyan
dotnet build .\MonsterCore.sln

Write-Host "Setup complete." -ForegroundColor Green
Write-Host "Run: dotnet run --project .\MonsterCore.App\MonsterCore.App.csproj"
