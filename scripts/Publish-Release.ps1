[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [string]$CommitMessage = "Release $Version"
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
if (-not (Get-Command git -ErrorAction SilentlyContinue)) { throw 'Git is required.' }
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'GitHub CLI is required.' }

$project = Join-Path $root 'src\RaahatVPN\RaahatVPN.csproj'
[xml]$xml = Get-Content $project
$propertyGroup = $xml.Project.PropertyGroup | Select-Object -First 1
$propertyGroup.Version = $Version
$propertyGroup.AssemblyVersion = "$Version.0"
$propertyGroup.FileVersion = "$Version.0"
$propertyGroup.InformationalVersion = $Version
$xml.Save($project)

$readme = Join-Path $root 'README.fa.md'
if (Test-Path $readme) {
    $content = Get-Content $readme -Raw
    $content = ([regex]::new('(?m)^# راحت VPN — نسخه .*$')).Replace($content, "# راحت VPN — نسخه $Version", 1)
    Set-Content -Path $readme -Value $content -Encoding UTF8
}
git add -A
git commit -m $CommitMessage
if ($LASTEXITCODE -ne 0) { throw 'Commit failed. Check git status.' }
$tag = "v$Version"
git tag -a $tag -m "Raahat VPN $tag"
if ($LASTEXITCODE -ne 0) { throw 'Tag creation failed.' }
git push origin main
if ($LASTEXITCODE -ne 0) { throw 'Push to main failed.' }
git push origin $tag
if ($LASTEXITCODE -ne 0) { throw 'Tag push failed.' }
Write-Host "Version $Version pushed. GitHub Actions will build the installer." -ForegroundColor Green
