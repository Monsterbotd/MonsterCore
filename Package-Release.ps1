[CmdletBinding()]
param([string]$OutputDirectory = (Join-Path $PSScriptRoot "artifacts\releases"),
      [switch]$Offline)
$ErrorActionPreference = 'Stop'
$version = ([xml](Get-Content -Raw (Join-Path $PSScriptRoot 'Directory.Build.props'))).Project.PropertyGroup.Version
$name = "MonsterCore-$version-win-x64"
$work = Join-Path $PSScriptRoot ("artifacts\package-" + [guid]::NewGuid().ToString("N"))
$stage = Join-Path $work $name
New-Item -ItemType Directory -Path $stage -Force | Out-Null
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$options = @('-c','Release','-r','win-x64','--self-contained','true','-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true','-p:EnableCompressionInSingleFile=true',
    '-p:PublishTrimmed=false','-p:DebugType=None','-p:UseSharedCompilation=false','-m:1')
if ($Offline) {
    $source = Join-Path $work 'empty-source'
    New-Item -ItemType Directory -Path $source | Out-Null
    $options += @('--source', $source, '-p:NuGetAudit=false')
}
foreach ($part in 'App','TestClient','Tests') {
    $project = "MonsterCore.$part"
    $folder = Join-Path $work $part
    dotnet publish (Join-Path $PSScriptRoot "$project\$project.csproj") @options -o $folder
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $project" }
    $exe = if ($part -eq 'App') { 'MonsterCore.exe' } else { "$project.exe" }
    Copy-Item -LiteralPath (Join-Path $folder "$project.exe") -Destination (Join-Path $stage $exe)
}
& (Join-Path $stage 'MonsterCore.Tests.exe') | Tee-Object -Variable checks
if ($LASTEXITCODE -ne 0) { throw 'Packaged tests failed' }
if ($checks -match '^SKIP') { throw 'Incomplete test coverage. Run packaging with local TCP connections enabled.' }
Copy-Item (Join-Path $PSScriptRoot 'Packaging\*') -Destination $stage
$manifest = Get-ChildItem -LiteralPath $stage -File | Sort-Object Name | ForEach-Object {
    (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash + '  ' + $_.Name
}
$manifest | Set-Content (Join-Path $stage 'SHA256SUMS.txt') -Encoding ASCII
$archive = Join-Path $OutputDirectory "$name.zip"
Compress-Archive -LiteralPath $stage -DestinationPath $archive -Force -CompressionLevel Fastest
(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash + "  $name.zip" |
    Set-Content "$archive.sha256" -Encoding ASCII
Write-Host "Created $archive"
