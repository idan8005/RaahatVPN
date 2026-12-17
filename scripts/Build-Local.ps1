[CmdletBinding()]
param(
    [switch]$BuildInstaller,
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\RaahatVPN\RaahatVPN.csproj'
$publish = Join-Path $root 'artifacts\publish'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '.NET 11 SDK was not found. Install it from https://dotnet.microsoft.com/download/dotnet/11.0'
}
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
New-Item -ItemType Directory -Path $publish -Force | Out-Null

dotnet publish $project -c $Configuration -r $Runtime --self-contained true -o $publish `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

Write-Host "Published application: $publish\RaahatVPN.exe" -ForegroundColor Green
if ($BuildInstaller) {
    New-Item -ItemType Directory -Path (Join-Path $root 'artifacts\installer') -Force | Out-Null
    [xml]$projectXml = Get-Content $project
    $version = [string]$projectXml.Project.PropertyGroup.Version
    $isccCandidates = @(
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
    )
    $iscc = $isccCandidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup 6 was not found. Install it from https://jrsoftware.org/isinfo.php' }
    & $iscc "/DAppVersion=$version" (Join-Path $root 'installer\RaahatVPN.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }
    Write-Host "Installer created in $root\artifacts\installer" -ForegroundColor Green
}
