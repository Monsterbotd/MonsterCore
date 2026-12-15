$ErrorActionPreference = "Stop"

Write-Host "ServerHost setup" -ForegroundColor Cyan

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET SDK was not found. Install the .NET 10 SDK, then rerun this script."
}

$version = dotnet --version
Write-Host "Found .NET SDK: $version"

if (-not (Test-Path ".\ServerHost.sln")) {
    dotnet new sln -n ServerHost --format sln
    dotnet sln .\ServerHost.sln add .\ServerHost.Shared\ServerHost.Shared.csproj
    dotnet sln .\ServerHost.sln add .\ServerHost.Networking\ServerHost.Networking.csproj
    dotnet sln .\ServerHost.sln add .\ServerHost.Core\ServerHost.Core.csproj
    dotnet sln .\ServerHost.sln add .\ServerHost.TestClient\ServerHost.TestClient.csproj
    dotnet sln .\ServerHost.sln add .\ServerHost.Tests\ServerHost.Tests.csproj
    dotnet sln .\ServerHost.sln add .\ServerHost.App\ServerHost.App.csproj
}

Write-Host "Restoring packages..." -ForegroundColor Cyan
dotnet restore .\ServerHost.sln

Write-Host "Building..." -ForegroundColor Cyan
dotnet build .\ServerHost.sln

Write-Host "Setup complete." -ForegroundColor Green
Write-Host "Run: dotnet run --project .\ServerHost.App\ServerHost.App.csproj"
