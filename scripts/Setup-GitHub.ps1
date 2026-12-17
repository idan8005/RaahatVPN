[CmdletBinding()]
param(
    [string]$RepositoryName = 'RaahatVPN',
    [string]$Description = 'Raahat VPN for Windows - free public relay discovery and OpenVPN client'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Require-Command([string]$Name, [string]$InstallHint) {
    if (-not (Get-Command $Name -ErrorAction SilentlyContinue)) {
        throw "$Name is required. $InstallHint"
    }
}
function Refresh-Path {
    $machinePath = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
    $env:Path = "$machinePath;$userPath"
}
function Ensure-Tool([string]$Name, [string]$PackageId, [string]$InstallUrl) {
    if (Get-Command $Name -ErrorAction SilentlyContinue) { return }
    if (-not (Get-Command winget.exe -ErrorAction SilentlyContinue)) {
        throw "$Name is missing. Install it from $InstallUrl, then run Setup-GitHub.cmd again."
    }
    Write-Host "Installing $Name..." -ForegroundColor Cyan
    & winget.exe install --id $PackageId --exact --accept-source-agreements --accept-package-agreements
    if ($LASTEXITCODE -ne 0) { throw "Could not install $Name using winget." }
    Refresh-Path
    if (-not (Get-Command $Name -ErrorAction SilentlyContinue)) {
        throw "$Name was installed but is not available in PATH. Restart Windows and run Setup-GitHub.cmd again."
    }
}
Ensure-Tool 'git' 'Git.Git' 'https://git-scm.com/download/win'
Ensure-Tool 'gh' 'GitHub.cli' 'https://cli.github.com/' 

Write-Host 'Checking GitHub login...' -ForegroundColor Cyan
& gh auth status
if ($LASTEXITCODE -ne 0) {
    Write-Host 'A browser login will open. Follow GitHub CLI instructions.' -ForegroundColor Yellow
    & gh auth login --web --git-protocol https
    if ($LASTEXITCODE -ne 0) { throw 'GitHub authentication failed.' }
}
$owner = (& gh api user --jq .login).Trim()
if (-not $owner) { throw 'Could not determine the authenticated GitHub account.' }
$fullName = "$owner/$RepositoryName"
$accountId = (& gh api user --jq .id).Trim()
if ($accountId -notmatch '^\d+$') { throw 'Could not determine the GitHub account ID.' }
Write-Host "Target repository: $fullName" -ForegroundColor Cyan

if (-not (Test-Path (Join-Path $root '.git'))) {
    git init
    if ($LASTEXITCODE -ne 0) { throw 'git init failed.' }
}
git branch -M main
if ($LASTEXITCODE -ne 0) { throw 'Could not set main branch.' }

git config user.name $owner
if ($LASTEXITCODE -ne 0) { throw 'Could not configure local Git author name.' }
git config user.email "$accountId+$owner@users.noreply.github.com"
if ($LASTEXITCODE -ne 0) { throw 'Could not configure local Git author email.' }

git add -A
if ($LASTEXITCODE -ne 0) { throw 'git add failed.' }
git diff --cached --quiet
if ($LASTEXITCODE -ne 0) {
    git commit -m 'Raahat VPN v0.0.3'
    if ($LASTEXITCODE -ne 0) { throw 'Initial commit failed.' }
}

$repoExists = $true
& gh repo view $fullName --json name | Out-Null
if ($LASTEXITCODE -ne 0) { $repoExists = $false }
if (-not $repoExists) {
    Write-Host 'Creating a new public GitHub repository and pushing the project...' -ForegroundColor Cyan
    & gh repo create $fullName --public --description $Description --source $root --remote origin --push
    if ($LASTEXITCODE -ne 0) { throw 'GitHub repository creation or push failed. Check repository permissions and try again.' }
}
else {
    $expected = "https://github.com/$fullName.git"
    $origin = git remote get-url origin 2>$null
    if ($LASTEXITCODE -ne 0) {
        git remote add origin $expected
        if ($LASTEXITCODE -ne 0) { throw 'Could not add origin remote.' }
    }
    elseif ($origin.Trim() -ne $expected -and $origin.Trim() -ne "git@github.com:$fullName.git") {
        throw "The existing origin remote points to '$origin'. Refusing to overwrite it automatically."
    }
    git push -u origin main
    if ($LASTEXITCODE -ne 0) { throw 'Push failed. The remote may contain unrelated commits; no force push was attempted.' }
}

$tag = 'v0.0.3'
$existingTag = git tag -l $tag
if (-not $existingTag) {
    git tag -a $tag -m "Raahat VPN $tag"
    if ($LASTEXITCODE -ne 0) { throw 'Could not create release tag.' }
}
git push origin $tag
if ($LASTEXITCODE -ne 0) { throw 'Could not push release tag.' }
Write-Host ''
Write-Host "GitHub repository is ready: https://github.com/$fullName" -ForegroundColor Green
Write-Host 'The v0.0.3 release workflow should now build the Windows installer.' -ForegroundColor Green
Write-Host 'Open the Actions tab to see the build, then Releases to get RaahatVPN-Setup.exe.' -ForegroundColor Green
