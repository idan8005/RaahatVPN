[CmdletBinding()]
param(
    [switch]$BuildInstaller,
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\RaahatVPN\RaahatVPN.csproj'
$artifacts = Join-Path $root 'artifacts'
$publish = Join-Path $artifacts 'publish'
$log = Join-Path $artifacts 'publish-local.log'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '.NET SDK was not found. Install .NET 11 SDK from https://dotnet.microsoft.com/download/dotnet/11.0'
}
if (-not (Test-Path $project)) {
    throw "Project file was not found: $project"
}

$sdkText = (& dotnet --version 2>&1 | Out-String).Trim()
$sdkExit = $LASTEXITCODE
if ($sdkExit -ne 0 -or -not $sdkText) {
    throw 'Unable to read the installed .NET SDK version. Run: dotnet --info'
}
try { $sdkVersion = [version]$sdkText } catch { throw "Unrecognized .NET SDK version: $sdkText" }
if ($sdkVersion.Major -lt 11) {
    throw "This project targets .NET 11. Installed SDK is $sdkText. Install .NET 11 SDK, then reopen PowerShell."
}

New-Item -ItemType Directory -Path $artifacts -Force | Out-Null
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
New-Item -ItemType Directory -Path $publish -Force | Out-Null

Write-Host "Using .NET SDK $sdkText" -ForegroundColor Cyan
Write-Host "Publishing self-contained $Runtime folder ($Configuration)..." -ForegroundColor Cyan

$publishArgs = @(
    'publish', $project,
    '-c', $Configuration,
    '-r', $Runtime,
    '--self-contained', 'true',
    '-o', $publish,
    '-p:DebugType=None'
)

$publishOutput = & dotnet @publishArgs 2>&1
$publishExitCode = $LASTEXITCODE
$publishOutput | Out-File -FilePath $log -Encoding utf8
$publishOutput | ForEach-Object { Write-Host $_ }

if ($publishExitCode -ne 0) {
    Write-Host ''
    Write-Host "dotnet publish failed with exit code $publishExitCode." -ForegroundColor Red
    Write-Host "Full diagnostic log: $log" -ForegroundColor Yellow
    throw "dotnet publish failed. Open $log and share its contents."
}

$exePath = Join-Path $publish 'RaahatVPN.exe'
if (-not (Test-Path $exePath)) {
    throw "Publish returned success but the executable was not found: $exePath. Review $log"
}
$required = @('DirectWriteForwarder.dll','PresentationNative_cor3.dll','wpfgfx_cor3.dll')
foreach ($name in $required) {
    if (-not (Test-Path (Join-Path $publish $name))) {
        throw "Required WPF runtime file is missing: $name"
    }
}

Write-Host "Published application folder: $publish" -ForegroundColor Green
Write-Host "Run the app using: $exePath" -ForegroundColor Cyan

if ($BuildInstaller) {
    $installerDir = Join-Path $artifacts 'installer'
    New-Item -ItemType Directory -Path $installerDir -Force | Out-Null
    [xml]$projectXml = Get-Content $project
    $version = [string]$projectXml.Project.PropertyGroup.Version

    $programFilesX86 = [Environment]::GetFolderPath('ProgramFilesX86')
    $programFiles = [Environment]::GetFolderPath('ProgramFiles')
    $isccCandidates = @(
        (Join-Path $programFilesX86 'Inno Setup 6\ISCC.exe'),
        (Join-Path $programFiles 'Inno Setup 6\ISCC.exe')
    )
    $iscc = $isccCandidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $iscc) {
        throw 'Inno Setup 6 was not found. Install it from https://jrsoftware.org/isinfo.php'
    }

    & $iscc "/DAppVersion=$version" (Join-Path $root 'installer\RaahatVPN.iss')
    $installerExitCode = $LASTEXITCODE
    if ($installerExitCode -ne 0) { throw "Inno Setup failed with exit code $installerExitCode." }
    Write-Host "Installer created in $installerDir" -ForegroundColor Green
}
